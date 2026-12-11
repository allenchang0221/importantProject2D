using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 題目文字資料：Resources/questionText.json（由題目圖片轉成的文字題幹、選項與圖表）。
/// 沒有文字資料的題目會照舊顯示整張題目圖。
/// </summary>
public static class QuestionBank
{
    [Serializable]
    public class Question
    {
        public string id;              // 題目圖檔名（不含副檔名），例如「中_ch6+歷屆+1+D」
        public string stem;            // 題幹（TextMeshPro 格式，可用 <sub> <sup>）
        public string[] options;       // A~D 選項文字
        public string figure;          // 題目的圖表：Resources/electronicFig/<figure>.png，沒有就空字串
        public string[] optionFigures; // 選項是圖時：A~D 各自的圖檔名（Resources/electronicFig），沒有就空陣列
        public string source;          // Source label
        public string topic;
        public string answer;
    }

    [Serializable]
    class Wrapper { public Question[] questions; }

    static Dictionary<string, Question> map;

    static Dictionary<string, Question> Map
    {
        get
        {
            if (map == null)
            {
                map = new Dictionary<string, Question>();
                TextAsset ta = Resources.Load<TextAsset>("questionText");
                if (ta != null)
                {
                    Wrapper w = JsonUtility.FromJson<Wrapper>(ta.text);
                    if (w != null && w.questions != null)
                        foreach (Question q in w.questions)
                            if (q != null && !string.IsNullOrEmpty(q.id)) map[q.id] = q;
                }
            }
            return map;
        }
    }

    /// <summary>取得題目的文字資料；沒有就回傳 null。</summary>
    public static Question Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        Question q;
        return Map.TryGetValue(id, out q) ? q : null;
    }

    public static string FormatForDisplay(Question q)
    {
        if (q == null) return "";
        var text = new StringBuilder(q.stem ?? "");
        if (q.options != null)
        {
            for (int i = 0; i < q.options.Length && i < 4; i++)
            {
                if (text.Length > 0) text.Append("\n\n");
                text.Append((char)('A' + i)).Append(". ").Append(q.options[i] ?? "");
            }
        }
        return text.ToString();
    }

    public static bool Has(string id) => Get(id) != null;

    public static IEnumerable<string> Ids => Map.Keys;

    public static Texture2D LoadFigure(string name)
    {
        return string.IsNullOrEmpty(name) ? null : Resources.Load<Texture2D>("electronicFig/" + name);
    }
}
