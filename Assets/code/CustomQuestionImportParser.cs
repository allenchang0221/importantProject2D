using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public sealed class CustomQuestionImportResult
{
    public List<QuestionBank.Question> questions = new List<QuestionBank.Question>();
    public string format;
    public string source;
    public string suggestedName;
}

public static class CustomQuestionImportParser
{
    static readonly Regex OptionMarker = new Regex(@"(?im)(?:^|\s)(?:[（(]\s*([A-D1-4])\s*[)）]|([A-D])\s*[.．、:：])\s*", RegexOptions.Compiled);

    public static CustomQuestionImportResult Parse(byte[] bytes, string fileName)
    {
        if (bytes == null || bytes.Length == 0) throw new InvalidDataException("匯入檔案是空的。");
        if (bytes.Length > 24 * 1024 * 1024) throw new InvalidDataException("檔案超過 24 MB，請先拆分題庫再匯入。");
        string extension = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var result = new CustomQuestionImportResult
        {
            source = DetectSource(fileName, ""),
            suggestedName = Path.GetFileNameWithoutExtension(fileName ?? "自訂題庫")
        };
        if (extension == ".pdf")
        {
            string text = ExtractPdfText(bytes);
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidDataException("這份 PDF 沒有可擷取的文字層。請匯入可選取文字的 PDF，或先用 OCR 將掃描頁轉成文字 PDF。");
            result.format = "PDF 文字層";
            result.source = DetectSource(fileName, text);
            result.questions = ParsePrintedText(text, result.source);
        }
        else
        {
            string content = DecodeText(bytes);
            ParseContent(content, extension, fileName, result);
        }
        if (result.questions.Count == 0)
            throw new InvalidDataException("檔案已讀取，但沒有找到同時包含題幹、選項和正確答案的選擇題。請確認答案在匯出檔內。");
        result.suggestedName = SafeSuggestedName(result.suggestedName, result.questions, result.source);
        NormalizeQuestionIds(result.questions, result.suggestedName, result.source);
        return result;
    }

    static string DecodeText(byte[] bytes)
    {
        using (var stream = new MemoryStream(bytes))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            return reader.ReadToEnd();
    }

    static void ParseContent(string content, string extension, string fileName, CustomQuestionImportResult result)
    {
        string trimmed = (content ?? "").TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (extension == ".csv")
        {
            result.format = "CSV";
            result.questions = ParseCsv(trimmed, result.source);
        }
        else if (extension == ".json" || trimmed.StartsWith("{") || trimmed.StartsWith("["))
        {
            result.format = "JSON";
            ParseJson(trimmed, result);
        }
        else if (extension == ".xhtml" || IsMoodleXhtml(trimmed))
        {
            result.source = "Moodle";
            result.format = "Moodle XHTML";
            result.questions = ParseMoodleXhtml(trimmed);
            if (result.questions.Count == 0)
                result.questions = ParseAiken(StripHtml(trimmed), result.source);
            if (result.questions.Count == 0)
                result.questions = ParsePrintedText(StripHtml(trimmed), result.source);
        }
        else if (extension == ".xml" || trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) ||
                 Regex.IsMatch(trimmed, @"(?is)^<quiz(?:\s|>)"))
        {
            if (Regex.IsMatch(trimmed, @"(?is)<quiz(?:\s|>)"))
            {
                result.format = "Moodle XML";
                ParseMoodleXml(trimmed, result);
            }
            else
            {
                result.format = "XML";
                ParseMoodleXml(trimmed, result);
            }
        }
        else if (extension == ".gift" || (extension == ".txt" && Regex.IsMatch(trimmed, @"(?m)^\s*[^{}\r\n]+\{[\s\S]*?[=~]")))
        {
            result.format = "Moodle GIFT";
            result.questions = ParseGift(trimmed, result.source);
        }
        else if (extension == ".html" || extension == ".htm" ||
                 trimmed.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
        {
            result.source = DetectSource(fileName, trimmed);
            string bankId = CustomQuestionHtmlParser.SafeBankId(result.suggestedName);
            result.questions = CustomQuestionHtmlParser.Parse(trimmed, fileName, bankId, result.suggestedName);
            result.format = result.source == "Moodle" ? "Moodle XHTML / HTML" : "HTML";
            if (result.questions.Count == 0)
            {
                result.questions = ParseAiken(StripHtml(trimmed), result.source);
                if (result.questions.Count == 0)
                    result.questions = ParsePrintedText(StripHtml(trimmed), result.source);
            }
        }
        else
        {
            result.format = "TXT";
            string source = DetectSource(fileName, trimmed);
            result.questions = ParseAiken(trimmed, source);
            if (result.questions.Count == 0 && Regex.IsMatch(trimmed, @"(?is)\{[^}]*[=~]"))
            {
                result.format = "Moodle GIFT";
                result.questions = ParseGift(trimmed, source);
            }
            if (result.questions.Count == 0) result.questions = ParsePrintedText(trimmed, source);
            result.source = source;
        }
        result.source = DetectSource(fileName, result.source + "\n" + trimmed);
        foreach (QuestionBank.Question q in result.questions)
            if (q != null) q.source = result.source;
        string jsonName = FindJsonBankName(trimmed);
        if (!string.IsNullOrWhiteSpace(jsonName))
        {
            result.suggestedName = jsonName;
            foreach (var q in result.questions) q.bankName = jsonName;
        }
    }

    static string DetectSource(string fileName, string content)
    {
        string all = (fileName ?? "") + "\n" + (content ?? "");
        if (all.IndexOf("levelup.tw", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("升級吧") || all.IndexOf("Level Up", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (all.IndexOf("subjectCode", StringComparison.OrdinalIgnoreCase) >= 0 && all.IndexOf("prompt", StringComparison.OrdinalIgnoreCase) >= 0 &&
             all.IndexOf("answers", StringComparison.OrdinalIgnoreCase) >= 0 && all.IndexOf("section", StringComparison.OrdinalIgnoreCase) >= 0))
            return "升級吧 Level Up";
        if (all.IndexOf("techcerti.bookmarks.tw", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("技檢通")) return "技檢通";
        if (all.IndexOf("wdasec.gov.tw", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("技能檢定中心") || all.Contains("勞動力發展署")) return "技能檢定中心";
        if (all.IndexOf("yamol.tw", StringComparison.OrdinalIgnoreCase) >= 0 || all.Contains("阿摩線上測驗")) return "阿摩線上測驗";
        if (all.Contains("考選部") || all.IndexOf("exam.gov.tw", StringComparison.OrdinalIgnoreCase) >= 0) return "考選部";
        if (Regex.IsMatch(all, @"(?is)<quiz(?:\s|>)") || all.Contains("<question type=") ||
            all.IndexOf("moodle", StringComparison.OrdinalIgnoreCase) >= 0 ||
            all.IndexOf("questiontext", StringComparison.OrdinalIgnoreCase) >= 0) return "Moodle";
        return "自訂題庫";
    }

    static string SafeSuggestedName(string fileName, List<QuestionBank.Question> questions, string source)
    {
        var first = questions.FirstOrDefault(q => !string.IsNullOrWhiteSpace(q.bankName) && q.bankName.Length <= 40);
        if (first != null) return first.bankName.Trim();
        string name = (fileName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Equals("data", StringComparison.OrdinalIgnoreCase) || name.Equals("questions", StringComparison.OrdinalIgnoreCase))
            return source == "自訂題庫" ? "匯入題庫" : source;
        return name;
    }

    static string FindJsonBankName(string json)
    {
        try
        {
            JToken root = JToken.Parse(json);
            foreach (string key in new[] { "bankName", "bank_name", "questionBankName", "categoryName", "examName", "subjectName" })
            {
                JToken value = FindFirstProperty(root, key);
                if (value != null && value.Type == JTokenType.String)
                {
                    string name = value.ToString().Trim();
                    if (name.Length > 0 && name.Length <= 40) return name;
                }
            }
        }
        catch (Newtonsoft.Json.JsonException) { }
        return "";
    }

    static JToken FindFirstProperty(JToken token, string key)
    {
        if (token is JObject obj)
        {
            JProperty direct = obj.Properties().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
            if (direct != null) return direct.Value;
            foreach (JProperty p in obj.Properties())
            {
                JToken found = FindFirstProperty(p.Value, key);
                if (found != null) return found;
            }
        }
        else if (token is JArray array)
        {
            foreach (JToken child in array)
            {
                JToken found = FindFirstProperty(child, key);
                if (found != null) return found;
            }
        }
        return null;
    }

    static void ParseJson(string json, CustomQuestionImportResult result)
    {
        JToken root;
        try { root = JToken.Parse(json); }
        catch (Newtonsoft.Json.JsonException e) { throw new InvalidDataException("JSON 格式錯誤：" + e.Message); }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        CollectJsonQuestions(root, result.questions, seen, result.source, 0);
        string name = FindJsonBankName(json);
        if (!string.IsNullOrWhiteSpace(name)) result.suggestedName = name;
    }

    static void CollectJsonQuestions(JToken token, List<QuestionBank.Question> output, HashSet<string> seen, string source, int depth)
    {
        if (token == null || depth > 20 || output.Count >= 10000) return;
        if (token is JObject obj)
        {
            var q = ParseJsonQuestion(obj, source);
            if (q != null)
            {
                string signature = q.stem + "|" + string.Join("|", q.options) + "|" + q.answer;
                if (seen.Add(signature)) output.Add(q);
            }
            foreach (JProperty property in obj.Properties())
                if (property.Value is JObject || property.Value is JArray)
                    CollectJsonQuestions(property.Value, output, seen, source, depth + 1);
        }
        else if (token is JArray array)
            foreach (JToken child in array) CollectJsonQuestions(child, output, seen, source, depth + 1);
    }

    static QuestionBank.Question ParseJsonQuestion(JObject obj, string source)
    {
        string stem = StringProperty(obj, "stem", "question", "questionText", "question_text", "prompt", "body", "content");
        JToken optionToken = Property(obj, "options", "choices", "answerOptions", "answer_options", "optionList", "option_list");
        List<JToken> optionNodes = new List<JToken>();
        if (optionToken is JArray optionArray)
            optionNodes.AddRange(optionArray);
        else if (optionToken is JObject optionObjectMap)
            optionNodes.AddRange(optionObjectMap.Properties()
                .OrderBy(p => JsonOptionOrder(p.Name))
                .Select(p => p.Value));
        if (string.IsNullOrWhiteSpace(stem) || optionNodes.Count < 2 || optionNodes.Count > 4) return null;

        JToken answerToken = Property(obj, "correctAnswer", "correct_answer", "answerKey", "answer_key", "correct", "key", "answer", "answers", "answerIndex", "answer_index");
        string explicitAnswer = TokenText(answerToken);
        int correctIndex = -1;
        var options = new string[4];
        var optionImageUrls = new string[4];
        int count = 0;
        foreach (JToken option in optionNodes)
        {
            string label = null, text = null, imageUrl = null;
            bool isCorrect = false;
            if (option is JObject optionObject)
            {
                label = StringProperty(optionObject, "label", "key", "letter");
                text = StringProperty(optionObject, "text", "content", "value", "title", "html", "option");
                imageUrl = StringProperty(optionObject, "imageUrl", "image_url", "figureUrl", "figure_url", "image");
                JToken correctToken = Property(optionObject, "isCorrect", "is_correct", "correct", "fraction");
                string correct = TokenText(correctToken);
                isCorrect = (correctToken != null && correctToken.Type == JTokenType.Boolean && correctToken.Value<bool>()) ||
                    correct == "true" || correct == "1" || correct == "100";
            }
            else text = TokenText(option);
            if (!string.IsNullOrWhiteSpace(label) && label.Length == 1)
            {
                char letter = char.ToUpperInvariant(label[0]);
                if (letter >= 'A' && letter <= 'D') count = letter - 'A';
                else if (letter >= '1' && letter <= '4') count = letter - '1';
            }
            if (count > 3) return null;
            options[count] = CleanText(text);
            optionImageUrls[count] = ToWebUrl(imageUrl);
            if (isCorrect)
            {
                if (correctIndex >= 0) return null;
                correctIndex = count;
            }
            count++;
        }
        if (correctIndex < 0 && answerToken is JArray answerArray && answerArray.Count == 1)
        {
            string arrayAnswer = TokenText(answerArray[0]);
            bool oneBasedAnswer = ReferenceEquals(Property(obj, "answers"), answerToken);
            if (oneBasedAnswer && int.TryParse(arrayAnswer, out int answerNumber) && answerNumber >= 1 && answerNumber <= 4)
                correctIndex = answerNumber - 1;
            else correctIndex = AnswerIndex(arrayAnswer, options);
        }
        if (correctIndex < 0 && answerToken != null && answerToken.Type != JTokenType.Array)
            correctIndex = AnswerIndex(explicitAnswer, options);
        if (correctIndex < 0 || correctIndex > 3) return null;
        var q = NewQuestion(stem, options, correctIndex, source);
        q.topic = CleanText(StringProperty(obj, "topic", "category", "subject", "chapter", "section"));
        q.id = CleanText(StringProperty(obj, "id", "uuid", "questionId", "question_id", "qid"));
        string questionImageUrl = ToWebUrl(StringProperty(obj, "figureUrl", "figure_url", "imageUrl", "image_url", "image"));
        if (!string.IsNullOrEmpty(questionImageUrl)) q.figureUrl = questionImageUrl;
        for (int i = 0; i < optionImageUrls.Length; i++)
            if (!string.IsNullOrEmpty(optionImageUrls[i])) q.optionFigureUrls[i] = optionImageUrls[i];
        return q;
    }

    static int JsonOptionOrder(string label)
    {
        if (string.IsNullOrEmpty(label)) return 9;
        char c = char.ToUpperInvariant(label[0]);
        if (c >= 'A' && c <= 'D') return c - 'A';
        if (c >= '1' && c <= '4') return c - '1';
        return 9;
    }

    static void ParseMoodleXml(string xml, CustomQuestionImportResult result)
    {
        var document = new XmlDocument { XmlResolver = null };
        try { document.LoadXml(xml); }
        catch (XmlException e) { throw new InvalidDataException("XML 格式錯誤：" + e.Message); }
        XmlNodeList nodes = document.SelectNodes("//*[local-name()='question']");
        if (nodes == null) return;
        string category = "";
        foreach (XmlNode node in nodes)
        {
            string type = Attr(node, "type");
            if (type == "category")
            {
                category = XmlText(node.SelectSingleNode(".//*[local-name()='category']//*[local-name()='text']"));
                continue;
            }
            if (type != "multichoice" && type != "truefalse") continue;
            string stemHtml = XmlText(node.SelectSingleNode("./*[local-name()='questiontext']/*[local-name()='text']"));
            string stem = CleanText(stemHtml);
            XmlNodeList answerNodes = node.SelectNodes("./*[local-name()='answer']");
            if (string.IsNullOrWhiteSpace(stem) || answerNodes == null || answerNodes.Count < 2) continue;
            string[] options = new string[4];
            int correctIndex = -1, index = 0, correctCount = 0;
            foreach (XmlNode answer in answerNodes)
            {
                if (index >= 4) { index++; continue; }
                options[index] = XmlText(answer.SelectSingleNode("./*[local-name()='text']"));
                double fraction;
                if (double.TryParse(Attr(answer, "fraction"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out fraction) && fraction > 0)
                { correctIndex = index; correctCount++; }
                index++;
            }
            if (index < 2 || index > 4 || correctCount != 1 || correctIndex < 0) continue;
            result.questions.Add(NewQuestion(stemHtml, options, correctIndex, "Moodle"));
        }
        if (!string.IsNullOrWhiteSpace(category)) result.suggestedName = CleanText(category);
    }

    static string Attr(XmlNode node, string name) => node?.Attributes?[name]?.Value ?? "";
    static string XmlText(XmlNode node) => node?.InnerText ?? "";

    static char OptionLetter(Match match)
    {
        string value = match.Groups[1].Success ? match.Groups[1].Value :
            (match.Groups.Count > 2 && match.Groups[2].Success ? match.Groups[2].Value : "");
        if (value.Length == 0) return '\0';
        char letter = char.ToUpperInvariant(value[0]);
        return letter >= '1' && letter <= '4' ? (char)('A' + letter - '1') : letter;
    }

    static bool IsMoodleXhtml(string value) =>
        Regex.IsMatch(value ?? "", @"(?is)<[^>]+class\s*=\s*['""][^'""]*(?:questiontext|qtext|answers?)[^'""]*['""]");

    static List<QuestionBank.Question> ParseMoodleXhtml(string xhtml)
    {
        var result = new List<QuestionBank.Question>();
        var document = new XmlDocument { XmlResolver = null };
        try
        {
            using (var reader = XmlReader.Create(new StringReader(xhtml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document.Load(reader);
        }
        catch (XmlException) { return result; }

        XmlNodeList questionNodes = document.SelectNodes("//*[contains(concat(' ', normalize-space(@class), ' '), ' question ')]");
        if (questionNodes == null) return result;
        foreach (XmlNode question in questionNodes)
        {
            XmlNode stemNode = question.SelectSingleNode(".//*[contains(@class, 'questiontext') or contains(@class, 'qtext')]");
            if (stemNode == null) continue;
            XmlNodeList answerNodes = question.SelectNodes(".//*[contains(concat(' ', normalize-space(@class), ' '), ' answer ') or contains(concat(' ', normalize-space(@class), ' '), ' option ')]");
            if (answerNodes == null || answerNodes.Count < 2)
                answerNodes = question.SelectNodes(".//li | .//label");
            if (answerNodes == null || answerNodes.Count < 2 || answerNodes.Count > 4) continue;
            var options = new string[4];
            int correct = -1, index = 0, correctCount = 0;
            foreach (XmlNode answer in answerNodes)
            {
                options[index] = answer.InnerXml;
                bool isCorrect = Regex.IsMatch(Attr(answer, "class"), @"(?i)\b(correct|right)\b") ||
                    string.Equals(Attr(answer, "data-correct"), "true", StringComparison.OrdinalIgnoreCase) ||
                    answer.SelectSingleNode(".//*[@checked or @aria-checked='true' or @data-correct='true']") != null;
                if (isCorrect) { correct = index; correctCount++; }
                index++;
            }
            if (correctCount == 1 && correct >= 0 && !string.IsNullOrWhiteSpace(CleanText(stemNode.InnerText)))
                result.Add(NewQuestion(stemNode.InnerXml, options, correct, "Moodle"));
        }
        return result;
    }

    static List<QuestionBank.Question> ParseAiken(string text, string source)
    {
        var result = new List<QuestionBank.Question>();
        string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var blocks = Regex.Split(normalized.Trim(), @"(?im)(?=^\s*ANSWER\s*:\s*[A-D]\b)");
        foreach (string block in blocks)
        {
            Match answerMatch = Regex.Match(block, @"(?im)^\s*ANSWER\s*:\s*([A-D])\b");
            if (!answerMatch.Success) continue;
            string body = block.Substring(0, answerMatch.Index).Trim();
            MatchCollection markers = Regex.Matches(body, @"(?im)^\s*([A-D])\s*[.)]\s*(.+?)\s*$");
            if (markers.Count < 2 || markers.Count > 4) continue;
            int first = markers[0].Index;
            string stem = body.Substring(0, first).Trim();
            var options = new string[4];
            bool valid = !string.IsNullOrWhiteSpace(stem);
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].Groups[1].Value[0] != (char)('A' + i)) { valid = false; break; }
                options[i] = CleanText(markers[i].Groups[2].Value);
            }
            int answer = answerMatch.Groups[1].Value[0] - 'A';
            if (valid && answer < markers.Count) result.Add(NewQuestion(stem, options, answer, source));
        }
        return result;
    }

    static List<QuestionBank.Question> ParseGift(string text, string source)
    {
        var result = new List<QuestionBank.Question>();
        MatchCollection blocks = Regex.Matches(text ?? "", @"(?s)(.*?\S.*?)\s*\{((?:\\.|[^}])*)\}");
        foreach (Match block in blocks)
        {
            string stem = CleanText(block.Groups[1].Value);
            if (stem.Length == 0) continue;
            string body = block.Groups[2].Value;
            MatchCollection answers = Regex.Matches(body, @"(?s)(?:^|(?<!\\)[=~])\s*(?:%[-+]?\d+(?:\.\d+)?%\s*)?((?:\\.|[^~={}])*)");
            var options = new string[4];
            int n = 0, correct = -1;
            foreach (Match answer in answers)
            {
                if (n >= 4) break;
                string value = CleanText(answer.Groups[1].Value.Replace("\\=", "=").Replace("\\~", "~"));
                if (value.Length == 0) continue;
                options[n] = value;
                if (answer.Value.TrimStart().StartsWith("=")) correct = n;
                else
                {
                    Match percentage = Regex.Match(answer.Value, @"%([-+]?\d+(?:\.\d+)?)%");
                    if (percentage.Success && double.TryParse(percentage.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double fraction) && fraction >= 99.99) correct = n;
                }
                n++;
            }
            if (n >= 2 && n <= 4 && correct >= 0)
                result.Add(NewQuestion(stem, options, correct, source));
        }
        return result;
    }

    static List<QuestionBank.Question> ParseCsv(string csv, string source)
    {
        List<List<string>> rows = ReadCsv(csv);
        var result = new List<QuestionBank.Question>();
        if (rows.Count == 0) return result;
        var header = rows[0].Select((h, i) => new { Key = NormalizeHeader(h), Index = i })
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Index, StringComparer.OrdinalIgnoreCase);
        int colQuestion = FindColumn(header, "question", "stem", "questiontext", "question_text", "題目", "題幹", "試題");
        int colAnswer = FindColumn(header, "answer", "correct", "correctanswer", "答案", "正解");
        int[] colOptions =
        {
            FindColumn(header, "a", "optiona", "choicea", "選項a", "選項一"),
            FindColumn(header, "b", "optionb", "choiceb", "選項b", "選項二"),
            FindColumn(header, "c", "optionc", "choicec", "選項c", "選項三"),
            FindColumn(header, "d", "optiond", "choiced", "選項d", "選項四")
        };
        bool hasHeader = colQuestion >= 0 && colAnswer >= 0 && colOptions[0] >= 0 && colOptions[1] >= 0;
        if (!hasHeader)
        {
            colQuestion = 0; colOptions = new[] { 1, 2, 3, 4 }; colAnswer = 5;
        }
        for (int row = hasHeader ? 1 : 0; row < rows.Count; row++)
        {
            List<string> values = rows[row];
            string stem = At(values, colQuestion);
            var options = new string[4];
            for (int i = 0; i < 4; i++) options[i] = CleanText(At(values, colOptions[i]));
            int correct = AnswerIndex(At(values, colAnswer), options);
            if (!string.IsNullOrWhiteSpace(stem) && correct >= 0 && !string.IsNullOrWhiteSpace(options[0]) && !string.IsNullOrWhiteSpace(options[1]))
                result.Add(NewQuestion(stem, options, correct, source));
        }
        return result;
    }

    static List<List<string>> ReadCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        string value = text ?? "";
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"')
            {
                if (quoted && i + 1 < value.Length && value[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == ',' && !quoted) { row.Add(cell.ToString()); cell.Length = 0; }
            else if ((c == '\n' || c == '\r') && !quoted)
            {
                if (c == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Length = 0;
                if (row.Any(x => x.Length > 0)) rows.Add(row);
                row = new List<string>();
            }
            else cell.Append(c);
        }
        row.Add(cell.ToString());
        if (row.Any(x => x.Length > 0)) rows.Add(row);
        return rows;
    }

    static string NormalizeHeader(string value) => Regex.Replace((value ?? "").ToLowerInvariant(), @"[\s_\-]", "");
    static int FindColumn(Dictionary<string, int> map, params string[] names) { foreach (string n in names) if (map.TryGetValue(NormalizeHeader(n), out int index)) return index; return -1; }
    static string At(List<string> cells, int index) => index >= 0 && index < cells.Count ? cells[index] : "";

    static List<QuestionBank.Question> ParsePrintedText(string text, string source)
    {
        var result = new List<QuestionBank.Question>();
        string clean = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        // PDF text extraction often loses line breaks. Re-introduce them before numbered question starts.
        clean = Regex.Replace(clean, @"(?<!^)(?<!\n)[ \t]{2,}(?=(?:第\s*)?\d{1,4}\s*[.、．:：)])", "\n");
        string[] lines = clean.Split('\n');
        var key = new Dictionary<int, int>();
        Match keyHeading = Regex.Match(clean, @"(?im)^\s*(?:答案|正確答案|解答|answer\s*key)\s*(?:(?:[:：].*)|$)");
        if (keyHeading.Success)
        {
            int keyStart = keyHeading.Index;
            string keyText = clean.Substring(keyStart);
            foreach (Match match in Regex.Matches(keyText, @"(?<!\d)(\d{1,4})\s*[.、:：)]?\s*[（(]?\s*([A-D1-4])\s*[）)]?(?![A-D1-4])", RegexOptions.IgnoreCase))
                if (int.TryParse(match.Groups[1].Value, out int n)) key[n] = AnswerIndex(match.Groups[2].Value, null);
            clean = clean.Substring(0, keyStart);
            lines = clean.Split('\n');
        }
        var starts = new List<int>();
        for (int i = 0; i < lines.Length; i++)
            if (Regex.IsMatch(lines[i], @"^\s*(?:第\s*)?\d{1,4}\s*[.、．:：)]\s*\S"))
                starts.Add(i);
        for (int ix = 0; ix < starts.Count; ix++)
        {
            int begin = starts[ix], end = ix + 1 < starts.Count ? starts[ix + 1] : lines.Length;
            string block = string.Join("\n", lines.Skip(begin).Take(end - begin));
            Match number = Regex.Match(lines[begin], @"^\s*(?:第\s*)?(\d{1,4})");
            int.TryParse(number.Groups[1].Value, out int id);
            string questionBody = Regex.Replace(block, @"^\s*(?:第\s*)?\d{1,4}\s*[.、．:：)]\s*", "");
            Match explicitAnswer = Regex.Match(questionBody, @"(?im)(?:正確)?答案\s*[:：]\s*[（(]?([A-D1-4])[）)]?(?![A-D1-4])|(?:答案)\s*[（(]([A-D1-4])[）)]?(?![A-D1-4])");
            int correct = explicitAnswer.Success ? AnswerIndex(explicitAnswer.Groups[1].Success ? explicitAnswer.Groups[1].Value : explicitAnswer.Groups[2].Value, null) :
                (key.TryGetValue(id, out int answer) ? answer : -1);
            MatchCollection marks = OptionMarker.Matches(questionBody);
            if (marks.Count < 2 || marks.Count > 4) continue;
            int first = marks[0].Index;
            string stem = questionBody.Substring(0, first).Trim();
            var options = new string[4];
            bool valid = stem.Length > 0;
            for (int i = 0; i < marks.Count && i < 4; i++)
            {
                char optionLetter = OptionLetter(marks[i]);
                if (optionLetter != (char)('A' + i)) { valid = false; break; }
                int optionStart = marks[i].Index + marks[i].Length;
                int optionEnd = i + 1 < marks.Count && i + 1 < 4 ? marks[i + 1].Index :
                    (explicitAnswer.Success ? Math.Min(explicitAnswer.Index, questionBody.Length) : questionBody.Length);
                options[i] = CleanText(questionBody.Substring(optionStart, Math.Max(0, optionEnd - optionStart)));
            }
            if (valid && correct >= 0 && correct < 4 && options[correct] != null && options.Take(2).All(s => !string.IsNullOrWhiteSpace(s)))
                result.Add(NewQuestion(stem, options, correct, source));
        }
        if (result.Count == 0)
        {
            MatchCollection marks = Regex.Matches(clean, @"(?im)^\s*(?:答案|正解)\s*(\d+)\s*[:：.、]\s*([A-D])\s*$");
            foreach (Match mark in marks)
                if (int.TryParse(mark.Groups[1].Value, out int n)) key[n] = mark.Groups[2].Value[0] - 'A';
        }
        return result;
    }

    static List<QuestionBank.Question> ParseGiftAndPlainDispatch(string text, string source)
    {
        var parsed = ParseAiken(text, source);
        return parsed.Count > 0 ? parsed : ParsePrintedText(text, source);
    }

    static string ExtractPdfText(byte[] bytes)
    {
        string latin = BytesToLatin(bytes);
        var unicodeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match stream in Regex.Matches(latin, @"stream\r?\n"))
        {
            int start = stream.Index + stream.Length;
            int end = latin.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) continue;
            int bodyEnd = end;
            if (bodyEnd > start && latin[bodyEnd - 1] == '\n') bodyEnd--;
            if (bodyEnd > start && latin[bodyEnd - 1] == '\r') bodyEnd--;
            byte[] raw = new byte[bodyEnd - start];
            for (int i = 0; i < raw.Length; i++) raw[i] = bytes[start + i];
            byte[] decoded = TryInflate(raw);
            string data = decoded == null ? BytesToLatin(raw) : BytesToLatin(decoded);
            ReadCMaps(data, unicodeMap);
        }

        var output = new StringBuilder();
        foreach (Match stream in Regex.Matches(latin, @"stream\r?\n"))
        {
            int start = stream.Index + stream.Length;
            int end = latin.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) continue;
            int bodyEnd = end;
            while (bodyEnd > start && (latin[bodyEnd - 1] == '\n' || latin[bodyEnd - 1] == '\r')) bodyEnd--;
            byte[] raw = new byte[bodyEnd - start];
            for (int i = 0; i < raw.Length; i++) raw[i] = bytes[start + i];
            byte[] decoded = TryInflate(raw);
            string data = decoded == null ? BytesToLatin(raw) : BytesToLatin(decoded);
            if (data.IndexOf("BT", StringComparison.Ordinal) < 0 || !Regex.IsMatch(data, @"(?:Tj|TJ|['""])")) continue;
            MatchCollection texts = Regex.Matches(data, @"(?s)(\((?:\\.|[^\\)])*\)|<[0-9A-Fa-f\s]+>)\s*Tj|\[((?:\\.|[^\]])*)\]\s*TJ|(\((?:\\.|[^\\)])*\)|<[0-9A-Fa-f\s]+>)\s*['""]");
            int lastTextEnd = -1;
            foreach (Match item in texts)
            {
                if (lastTextEnd >= 0)
                {
                    string between = data.Substring(lastTextEnd, item.Index - lastTextEnd);
                    output.Append(Regex.IsMatch(between, @"T\*|(?<![A-Za-z])(?:Td|TD|Tm)(?![A-Za-z])") ? '\n' : ' ');
                }
                string payload = item.Groups[1].Success ? item.Groups[1].Value : item.Groups[2].Success
                    ? Regex.Match(item.Groups[2].Value, @"(?s)(?:\((?:\\.|[^\\)])*\)|<[0-9A-Fa-f\s]+>)").Value
                    : item.Groups[3].Value;
                if (item.Groups[2].Success && !item.Groups[1].Success)
                {
                    MatchCollection fragments = Regex.Matches(item.Groups[2].Value, @"(?s)(?:\((?:\\.|[^\\)])*\)|<[0-9A-Fa-f\s]+>)");
                    bool firstFragment = true;
                    foreach (Match fragment in fragments)
                    {
                        if (!firstFragment) output.Append(' ');
                        output.Append(DecodePdfString(fragment.Value, unicodeMap));
                        firstFragment = false;
                    }
                }
                else output.Append(DecodePdfString(payload, unicodeMap));
                lastTextEnd = item.Index + item.Length;
            }
            output.Append('\n');
        }
        return output.ToString();
    }

    static void ReadCMaps(string data, Dictionary<string, string> map)
    {
        foreach (Match block in Regex.Matches(data, @"(?s)beginbfchar(.*?)endbfchar"))
            foreach (Match pair in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>"))
                map[pair.Groups[1].Value] = DecodeUnicodeHex(pair.Groups[2].Value);
        foreach (Match block in Regex.Matches(data, @"(?s)beginbfrange(.*?)endbfrange"))
        {
            foreach (Match range in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(?:<([0-9A-Fa-f]+)>|\[((?:\s*<[0-9A-Fa-f]+>\s*)+)\])"))
            {
                int start = HexInt(range.Groups[1].Value), end = HexInt(range.Groups[2].Value);
                if (end < start || end - start > 4096) continue;
                if (range.Groups[3].Success)
                {
                    int first = HexInt(range.Groups[3].Value);
                    for (int i = 0; i <= end - start; i++)
                        map[HexKey(start + i, range.Groups[1].Value.Length)] = DecodeUnicodeHex(HexKey(first + i, range.Groups[3].Value.Length));
                }
                else
                {
                    MatchCollection values = Regex.Matches(range.Groups[4].Value, @"<([0-9A-Fa-f]+)>");
                    for (int i = 0; i < values.Count && i <= end - start; i++)
                        map[HexKey(start + i, range.Groups[1].Value.Length)] = DecodeUnicodeHex(values[i].Groups[1].Value);
                }
            }
        }
    }

    static string DecodePdfString(string value, Dictionary<string, string> unicodeMap)
    {
        if (value.StartsWith("<"))
        {
            string hex = Regex.Replace(value.Trim('<', '>'), @"\s", "");
            if (unicodeMap.Count > 0)
            {
                var decoded = new StringBuilder();
                int pos = 0;
                int[] lengths = unicodeMap.Keys.Select(k => k.Length).Distinct().OrderByDescending(n => n).ToArray();
                while (pos < hex.Length)
                {
                    bool matched = false;
                    foreach (int length in lengths)
                        if (pos + length <= hex.Length && unicodeMap.TryGetValue(hex.Substring(pos, length), out string letter))
                        { decoded.Append(letter); pos += length; matched = true; break; }
                    if (matched) continue;
                    if (pos + 4 <= hex.Length) { decoded.Append(DecodeUnicodeHex(hex.Substring(pos, 4))); pos += 4; }
                    else { pos += 2; decoded.Append(' '); }
                }
                return decoded.ToString();
            }
            if (hex.StartsWith("FEFF", StringComparison.OrdinalIgnoreCase)) return DecodeUnicodeHex(hex.Substring(4));
            return Regex.Replace(hex, @"([0-9A-Fa-f]{2})", m => ((char)HexInt(m.Groups[1].Value)).ToString());
        }
        string literal = value.Length >= 2 ? value.Substring(1, value.Length - 2) : "";
        literal = Regex.Replace(literal, @"\\([nrtbf()\\])", m =>
        {
            switch (m.Groups[1].Value) { case "n": return "\n"; case "r": return "\r"; case "t": return "\t"; case "b": return "\b"; case "f": return "\f"; default: return m.Groups[1].Value; }
        });
        literal = Regex.Replace(literal, @"\\([0-7]{1,3})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());
        return literal;
    }

    static byte[] TryInflate(byte[] bytes)
    {
        if (bytes.Length < 6 || (bytes[0] & 0x0F) != 8) return null;
        try
        {
            using (var input = new MemoryStream(bytes, 2, bytes.Length - 6))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            { deflate.CopyTo(output); return output.ToArray(); }
        }
        catch { return null; }
    }

    static string BytesToLatin(byte[] bytes)
    {
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i];
        return new string(chars);
    }

    static int HexInt(string value) { int result; return int.TryParse(value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out result) ? result : 0; }
    static string HexKey(int value, int length) => value.ToString("X").PadLeft(length, '0');
    static string DecodeUnicodeHex(string hex)
    {
        var output = new StringBuilder();
        for (int i = 0; i + 3 < hex.Length; i += 4)
        {
            int code = HexInt(hex.Substring(i, 4));
            if (code >= 0xD800 && code <= 0xDBFF && i + 7 < hex.Length)
            {
                int low = HexInt(hex.Substring(i + 4, 4));
                if (low >= 0xDC00 && low <= 0xDFFF)
                { output.Append(char.ConvertFromUtf32(0x10000 + ((code - 0xD800) << 10) + low - 0xDC00)); i += 4; continue; }
            }
            output.Append((char)code);
        }
        return output.ToString();
    }

    static string StripHtml(string html)
    {
        string value = Regex.Replace(html ?? "", @"(?is)<(script|style)\b.*?</\1>", "");
        value = Regex.Replace(value, @"(?i)<br\s*/?>|</(?:p|li|div|tr|h[1-6])\s*>", "\n");
        return CleanText(System.Net.WebUtility.HtmlDecode(Regex.Replace(value, @"(?is)<[^>]*>", " ")));
    }

    static string CleanText(string value)
    {
        string text = Regex.Replace(value ?? "", @"(?is)<(script|style)\b.*?</\1>", "");
        text = Regex.Replace(text, @"(?i)<br\s*/?>|</p\s*>", "\n");
        text = Regex.Replace(text, @"(?is)<img\b[^>]*>", "");
        text = Regex.Replace(text, @"(?is)<[^>]+>", "");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[\t \u00A0]+", " ");
        return Regex.Replace(text, @"\s{3,}", "\n\n").Trim();
    }

    static string TokenText(JToken token)
    {
        if (token == null) return "";
        if (token.Type == JTokenType.String || token.Type == JTokenType.Integer || token.Type == JTokenType.Float) return token.ToString();
        return "";
    }
    static JToken Property(JObject obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            JProperty property = obj.Properties().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
            if (property != null) return property.Value;
        }
        return null;
    }
    static string StringProperty(JObject obj, params string[] keys) => TokenText(Property(obj, keys));

    static int AnswerIndex(string answer, string[] options)
    {
        string value = (answer ?? "").Trim();
        if (value.Length == 0) return -1;
        Match letter = Regex.Match(value, @"(?i)^(?:答案|answer)?\s*[（(]?\s*([A-D])\s*[）)]?(?:\s*[.、:：)].*)?$");
        if (letter.Success) return char.ToUpperInvariant(letter.Groups[1].Value[0]) - 'A';
        Match numberLabel = Regex.Match(value, @"^[（(]?\s*([1-4])\s*[）)]?\s*[.、:：]?$");
        if (numberLabel.Success) return numberLabel.Groups[1].Value[0] - '1';
        if (int.TryParse(value, out int number) && number == 0) return 0;
        if (options != null)
            for (int i = 0; i < options.Length; i++)
                if (!string.IsNullOrEmpty(options[i]) && string.Equals(CleanText(value), CleanText(options[i]), StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    static QuestionBank.Question NewQuestion(string stem, string[] options, int answer, string source)
    {
        string[] textOptions = new string[4];
        var optionUrls = new string[4];
        for (int i = 0; i < textOptions.Length; i++)
        {
            string option = options != null && i < options.Length ? options[i] : "";
            textOptions[i] = CleanText(option);
            optionUrls[i] = FirstImageUrl(option);
        }
        return new QuestionBank.Question
        {
            stem = CleanText(stem),
            options = textOptions,
            answer = ((char)('A' + answer)).ToString(),
            source = source ?? "",
            figureUrl = FirstImageUrl(stem),
            optionFigures = new string[4],
            optionFigureUrls = optionUrls
        };
    }

    static string ToWebUrl(string value)
    {
        string url = (value ?? "").Trim();
        return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? url : "";
    }

    static string FirstImageUrl(string markup)
    {
        Match match = Regex.Match(markup ?? "", @"(?is)<img\b[^>]*\bsrc\s*=\s*(['""])(.*?)\1");
        if (!match.Success) return "";
        return ToWebUrl(System.Net.WebUtility.HtmlDecode(match.Groups[2].Value));
    }

    static void NormalizeQuestionIds(List<QuestionBank.Question> questions, string bankName, string source)
    {
        string prefix = CustomQuestionHtmlParser.SafeBankId(bankName);
        for (int i = 0; i < questions.Count; i++)
        {
            QuestionBank.Question q = questions[i];
            q.id = "custom_" + prefix + "_" + (i + 1).ToString("D4");
            q.bankId = prefix;
            q.bankName = bankName;
            if (string.IsNullOrWhiteSpace(q.source)) q.source = source;
            if (q.options == null || q.options.Length != 4) Array.Resize(ref q.options, 4);
            if (q.optionFigures == null || q.optionFigures.Length != 4) Array.Resize(ref q.optionFigures, 4);
            if (q.optionFigureUrls == null || q.optionFigureUrls.Length != 4) Array.Resize(ref q.optionFigureUrls, 4);
        }
    }
}