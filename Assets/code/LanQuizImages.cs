using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>以房主選定的題目建立圖片清單。對方只能按清單索引請求，不接受任意路徑。</summary>
internal sealed class LanQuizImages
{
    const int MaxSide = 2048;
    const int MaxBytes = 18 * 1024 * 1024;
    readonly List<string> keys = new List<string>();
    readonly Dictionary<string, byte[]> received = new Dictionary<string, byte[]>();
    readonly Dictionary<string, Texture2D> displayed = new Dictionary<string, Texture2D>();

    public int Count => keys.Count;
    public static string Page(string id) => "electronic/" + id;
    public static string Figure(string name, string url) =>
        !string.IsNullOrEmpty(name) ? "electronicFig/" + name : url;

    public static IEnumerable<string> KeysFor(QuestionBank.Question q)
    {
        if (string.IsNullOrWhiteSpace(q.stem))
        {
            yield return Page(q.id);
            yield break;
        }
        string main = Figure(q.figure, q.figureUrl);
        if (!string.IsNullOrWhiteSpace(main)) yield return main;
        for (int i = 0; i < 4; i++)
        {
            string option = Figure(Option(q.optionFigures, i), Option(q.optionFigureUrls, i));
            if (!string.IsNullOrWhiteSpace(option)) yield return option;
        }
    }

    public void Prepare(IEnumerable<QuestionBank.Question> questions)
    {
        Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in questions)
            foreach (string key in KeysFor(q))
                if (seen.Add(key)) keys.Add(key);
    }

    static string Option(string[] values, int index) =>
        values != null && index < values.Length ? values[index] : null;

    public static bool IsRemote(string key) =>
        key.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public static Texture2D Local(string key)
    {
        if (IsRemote(key)) return QuestionBank.LoadCachedRemoteFigure(key);
        if (!key.StartsWith("electronic/", StringComparison.Ordinal) &&
            !key.StartsWith("electronicFig/", StringComparison.Ordinal)) return null;
        return Resources.Load<Texture2D>(key);
    }

    public bool HasLocal(int index) => Local(keys[index]) != null;

    public string Export(int index)
    {
        try
        {
            Texture2D texture = Local(keys[index]);
            if (texture == null) return null;
            byte[] bytes = ToPng(texture);
            return bytes.Length <= MaxBytes ? Convert.ToBase64String(bytes) : null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("對戰圖片轉換失敗：" + e.Message);
            return null;
        }
    }

    // 以 PNG 保留線條及透明度，也支援未開啟 Read/Write 的內建貼圖。
    static byte[] ToPng(Texture2D source)
    {
        float scale = Mathf.Min(1f, (float)MaxSide / Mathf.Max(source.width, source.height));
        int width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Texture2D copy = null;
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            copy.Apply();
            return copy.EncodeToPNG();
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            if (copy != null) UnityEngine.Object.Destroy(copy);
        }
    }

    // 只保留壓縮資料，切題時銷毀上一題解碼出的貼圖。
    public bool Store(int index, string encoded)
    {
        if (index < 0 || index >= keys.Count || string.IsNullOrEmpty(encoded) || encoded.Length > MaxBytes / 3 * 4)
            return false;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException) { return false; }
        if (bytes.Length < 33 || bytes[0] != 137 || bytes[1] != 80 || bytes[2] != 78 || bytes[3] != 71 ||
            !ValidDimension(bytes, 16) || !ValidDimension(bytes, 20)) return false;
        received[keys[index]] = bytes;
        return true;
    }

    static bool ValidDimension(byte[] bytes, int offset)
    {
        int size = (bytes[offset + 2] << 8) | bytes[offset + 3];
        return bytes[offset] == 0 && bytes[offset + 1] == 0 && size > 0 && size <= MaxSide;
    }

    public Texture2D Resolve(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (!received.TryGetValue(key, out byte[] bytes)) return Local(key);
        if (displayed.TryGetValue(key, out Texture2D existing)) return existing;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!texture.LoadImage(bytes, true))
        {
            UnityEngine.Object.Destroy(texture);
            return null;
        }
        displayed.Add(key, texture);
        return texture;
    }

    public void ReleaseDisplayed()
    {
        foreach (var texture in displayed.Values) UnityEngine.Object.Destroy(texture);
        displayed.Clear();
    }

    public void Clear()
    {
        ReleaseDisplayed();
        received.Clear();
        keys.Clear();
    }
}
