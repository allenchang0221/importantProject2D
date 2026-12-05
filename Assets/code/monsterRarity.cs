using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 怪物稀有度。依怪物編號（圖檔名前面的數字）分配：
///   普通 ★     ：基本史萊姆、哥布林、骷髏、僵屍
///   稀有 ★★    ：屬性史萊姆、半獸人祭司、幽靈、精靈、傀儡
///   史詩 ★★★   ：惡靈、王級史萊姆、強化哥布林、元素精靈、熔岩傀儡、吸血鬼、怨靈、女妖
///   傳說 ★★★★  ：暗影/死靈騎士、巫妖、惡魔、魔王、詛咒之靈、骨巨人、暗影巨像、混沌之靈、虛空魔物
/// 想調整的話，改下面的編號清單即可。
/// </summary>
public static class monsterRarity
{
    public enum Tier { Common = 1, Rare = 2, Epic = 3, Legendary = 4 }

    static readonly int[] rare      = { 10, 13, 14, 15, 18, 20, 21, 24, 25, 26, 27, 28, 41, 42 };
    static readonly int[] epic      = { 22, 23, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 43, 44, 45, 46, 47, 53, 54, 55 };
    static readonly int[] legendary = { 48, 49, 50, 51, 52, 56, 57, 58, 59, 60 };

    static Dictionary<int, Tier> table;

    /// <summary>spriteName 例如 "31_史萊姆王"</summary>
    public static Tier Get(string spriteName)
    {
        if (table == null)
        {
            table = new Dictionary<int, Tier>();
            foreach (int n in rare) table[n] = Tier.Rare;
            foreach (int n in epic) table[n] = Tier.Epic;
            foreach (int n in legendary) table[n] = Tier.Legendary;
        }
        int num = 0;
        if (!string.IsNullOrEmpty(spriteName))
        {
            int i = spriteName.IndexOf('_');
            int.TryParse(i > 0 ? spriteName.Substring(0, i) : spriteName, out num);
        }
        Tier t;
        return table.TryGetValue(num, out t) ? t : Tier.Common;
    }

    public static string Label(Tier t)
    {
        switch (t)
        {
            case Tier.Rare: return "稀有";
            case Tier.Epic: return "史詩";
            case Tier.Legendary: return "傳說";
            default: return "普通";
        }
    }

    /// <summary>
    /// 依稀有度抽題目難度（題目檔名開頭的「易 / 中 / 難」）：
    ///   普通 → 易；稀有 → 易 30%、中 70%；史詩 → 中 60%、難 40%；傳說 → 難
    /// </summary>
    public static string PickDifficulty(Tier t)
    {
        float r = Random.value;
        switch (t)
        {
            case Tier.Rare: return r < 0.3f ? "易" : "中";
            case Tier.Epic: return r < 0.6f ? "中" : "難";
            case Tier.Legendary: return "難";
            default: return "易";
        }
    }

    public static string Stars(Tier t) => new string('★', (int)t);

    /// <summary>「★★★ 史詩」這種標籤文字</summary>
    public static string Tag(Tier t) => Stars(t) + " " + Label(t);

    /// <summary>給淺色底（圖鑑紙張）用的深一點的顏色</summary>
    public static Color DarkColor(Tier t)
    {
        Color c = Color(t);
        return t == Tier.Common ? new Color(0.40f, 0.42f, 0.46f) : new Color(c.r * 0.75f, c.g * 0.75f, c.b * 0.75f);
    }

    static Dictionary<Tier, Texture2D> halos;
    /// <summary>稀有度顏色的圓形光暈（中間亮、往外漸淡）</summary>
    public static Texture2D Halo(Tier t)
    {
        if (halos == null) halos = new Dictionary<Tier, Texture2D>();
        Texture2D tex;
        if (halos.TryGetValue(t, out tex) && tex != null) return tex;
        const int n = 128;
        Color c = Color(t);
        tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                px[y * n + x] = new Color(c.r, c.g, c.b, a * a * 0.6f);
            }
        tex.SetPixels(px);
        tex.Apply();
        tex.hideFlags = HideFlags.DontSave;
        halos[t] = tex;
        return tex;
    }

    public static Color Color(Tier t)
    {
        switch (t)
        {
            case Tier.Rare: return new Color(0.30f, 0.62f, 1.00f);
            case Tier.Epic: return new Color(0.72f, 0.42f, 1.00f);
            case Tier.Legendary: return new Color(1.00f, 0.76f, 0.20f);
            default: return new Color(0.72f, 0.76f, 0.82f);
        }
    }
}
