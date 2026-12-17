using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

/// <summary>讀取題庫匯出的 HTML，只將題目內容轉成資料，不執行其中的標記或指令。</summary>
public static class CustomQuestionHtmlParser
{
    public static List<QuestionBank.Question> Parse(string html, string fileName)
    {
        string bankId = SafeBankId(fileName);
        return Parse(html, fileName, bankId, fileName);
    }

    public static List<QuestionBank.Question> Parse(string html, string fileName, string bankId, string bankName)
    {
        var result = new List<QuestionBank.Question>();
        if (string.IsNullOrEmpty(html)) return result;

        MatchCollection rowStarts = Regex.Matches(html, "(?is)<div\\s+class=\"item-row\\b[^\"]*\"[^>]*>");
        string safeName = SafeBankId(bankId);
        string displayName = string.IsNullOrWhiteSpace(bankName) ? (fileName ?? "自訂題庫") : bankName.Trim();

        for (int row = 0; row < rowStarts.Count; row++)
        {
            int start = rowStarts[row].Index;
            int end = row + 1 < rowStarts.Count ? rowStarts[row + 1].Index : html.IndexOf("</body>", start, System.StringComparison.OrdinalIgnoreCase);
            if (end < start) end = html.Length;
            string chunk = html.Substring(start, end - start);

            Match bodyMatch = Regex.Match(chunk,
                "(?is)<div\\s+class=\"item-body\\b[^\"]*\"[^>]*>(.*?)(?:<div\\s+style=\"text-align\\s*:\\s*right[^\"]*\"|$)");
            if (!bodyMatch.Success) continue;
            string body = bodyMatch.Groups[1].Value;
            string header = chunk.Substring(0, bodyMatch.Index);
            Match answerMatch = Regex.Match(header, "(?is)class=\"text-center\"[^>]*>\\s*([A-D])\\s*</div>");
            if (!answerMatch.Success) continue;

            MatchCollection optionMarkers = Regex.Matches(body, @"\(\s*([A-D])\s*\)");
            int firstOption = FindOptionSequence(optionMarkers);
            if (firstOption < 0) continue;

            var q = new QuestionBank.Question
            {
                id = "custom_" + safeName + "_" + (row + 1).ToString("D2"),
                bankId = safeName,
                bankName = displayName,
                answer = answerMatch.Groups[1].Value,
                source = ReadSource(chunk),
                options = new string[4],
                optionFigures = new string[4],
                optionFigureUrls = new string[4]
            };

            Match first = optionMarkers[firstOption];
            string stemHtml = body.Substring(0, first.Index);
            List<string> stemImages = ReadImageUrls(stemHtml);
            if (stemImages.Count > 0) q.figureUrl = stemImages[0];
            q.stem = CleanHtml(stemHtml);

            bool valid = !string.IsNullOrWhiteSpace(q.stem);
            for (int i = 0; i < 4; i++)
            {
                Match marker = optionMarkers[firstOption + i];
                if (marker.Groups[1].Value[0] != (char)('A' + i)) { valid = false; break; }
                int optionStart = marker.Index + marker.Length;
                int optionEnd = i < 3 ? optionMarkers[firstOption + i + 1].Index : body.Length;
                string optionHtml = body.Substring(optionStart, optionEnd - optionStart);
                List<string> optionImages = ReadImageUrls(optionHtml);
                if (optionImages.Count > 0) q.optionFigureUrls[i] = optionImages[0];
                q.options[i] = CleanHtml(optionHtml);
            }
            if (valid) result.Add(q);
        }
        return result;
    }

    public static string SafeBankId(string name)
    {
        string safe = Regex.Replace(name ?? "題庫", @"[^\p{L}\p{Nd}-]+", "_").Trim('_');
        return string.IsNullOrEmpty(safe) ? "題庫" : safe;
    }

    static int FindOptionSequence(MatchCollection markers)
    {
        for (int i = 0; i + 3 < markers.Count; i++)
        {
            bool sequence = true;
            for (int j = 0; j < 4; j++)
                if (markers[i + j].Groups[1].Value[0] != (char)('A' + j)) { sequence = false; break; }
            if (sequence) return i;
        }
        return -1;
    }

    static List<string> ReadImageUrls(string html)
    {
        var urls = new List<string>();
        MatchCollection matches = Regex.Matches(html, "(?is)<img\\b[^>]*\\bsrc\\s*=\\s*(['\"])(.*?)\\1[^>]*>");
        foreach (Match match in matches)
        {
            string url = WebUtility.HtmlDecode(match.Groups[2].Value).Trim();
            if (!string.IsNullOrEmpty(url)) urls.Add(url);
        }
        return urls;
    }

    static string ReadSource(string chunk)
    {
        Match match = Regex.Match(chunk, "(?is)<div\\s+style=\"text-align\\s*:\\s*right[^\"]*\"[^>]*>(.*?)</div>");
        return match.Success ? CleanHtml(match.Groups[1].Value).Trim('【', '】', ' ', '\r', '\n', '\t') : "";
    }

    internal static string CleanHtml(string html)
    {
        string text = Regex.Replace(html ?? "", "(?is)<(script|style)\\b.*?</\\1>", "");
        text = Regex.Replace(text, "(?i)<br\\s*/?>", "\n");
        text = Regex.Replace(text, "(?i)</p\\s*>", "\n");
        text = Regex.Replace(text, "(?i)<\\s*(sup|sub)\\b[^>]*>", "<$1>");
        text = Regex.Replace(text, "(?i)</\\s*(sup|sub)\\s*>", "</$1>");
        text = Regex.Replace(text, "(?is)<img\\b[^>]*>", "");
        text = Regex.Replace(text, "(?is)<(?!/?(?:sup|sub)\\b)[^>]+>", "");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, "<(?!/?(?:sup|sub)>)", "&lt;");
        text = Regex.Replace(text, "[ \\t]+\\r?\\n", "\n");
        text = Regex.Replace(text, "\\r\\n?", "\n");
        text = Regex.Replace(text, "\\n{3,}", "\n\n");
        return text.Trim();
    }
}
