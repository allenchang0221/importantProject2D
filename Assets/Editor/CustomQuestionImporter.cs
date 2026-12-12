using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>匯入題庫網站匯出的 HTML；只讀取題目文字、選項、正解及圖片網址，不執行 HTML 內容。</summary>
public static class CustomQuestionImporter
{
    const string OutputPath = "Assets/Resources/customQuestionText.json";

    [Serializable]
    sealed class Wrapper { public QuestionBank.Question[] questions; }

    [MenuItem("題庫/匯入自訂題庫（HTML）")]
    static void ImportFromMenu()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        string path = EditorUtility.OpenFilePanel("選擇個人題庫匯出 HTML", Directory.Exists(downloads) ? downloads : Application.dataPath, "html");
        if (string.IsNullOrEmpty(path)) return;

        try
        {
            string html = File.ReadAllText(path, Encoding.UTF8);
            List<QuestionBank.Question> imported = Parse(html, Path.GetFileNameWithoutExtension(path));
            if (imported.Count == 0)
            {
                EditorUtility.DisplayDialog("匯入失敗", "沒有找到可匯入的題目。請確認是題庫匯出的 HTML，且每題有標記正確答案。", "確定");
                return;
            }

            Wrapper existing = File.Exists(OutputPath)
                ? JsonUtility.FromJson<Wrapper>(File.ReadAllText(OutputPath, Encoding.UTF8))
                : null;
            var byId = new Dictionary<string, QuestionBank.Question>();
            if (existing != null && existing.questions != null)
                foreach (QuestionBank.Question q in existing.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id)) byId[q.id] = q;

            int added = 0, updated = 0;
            foreach (QuestionBank.Question q in imported)
            {
                if (byId.ContainsKey(q.id)) updated++;
                else added++;
                byId[q.id] = q;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
            File.WriteAllText(OutputPath, JsonUtility.ToJson(new Wrapper { questions = byId.Values.ToArray() }, true), new UTF8Encoding(false));
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("匯入完成", "新增 " + added + " 題，更新 " + updated + " 題。\n已匯入的題目會出現在「自訂題庫」科目，作答時會依檔案標記的答案判分。", "確定");
            Debug.Log("自訂題庫匯入完成：新增 " + added + " 題，更新 " + updated + " 題。來源：" + path);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorUtility.DisplayDialog("匯入失敗", e.Message, "確定");
        }
    }

    static List<QuestionBank.Question> Parse(string html, string fileName)
    {
        var result = new List<QuestionBank.Question>();
        MatchCollection rowStarts = Regex.Matches(html, "(?is)<div\\s+class=\"item-row\\b[^\"]*\"[^>]*>");
        string safeName = Regex.Replace(fileName ?? "題庫", @"[^\p{L}\p{Nd}-]+", "_").Trim('_');
        if (string.IsNullOrEmpty(safeName)) safeName = "題庫";

        for (int row = 0; row < rowStarts.Count; row++)
        {
            int start = rowStarts[row].Index;
            int end = row + 1 < rowStarts.Count ? rowStarts[row + 1].Index : html.IndexOf("</body>", start, StringComparison.OrdinalIgnoreCase);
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

    static string CleanHtml(string html)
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
