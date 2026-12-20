using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 在 UI 裡畫折線圖（特性曲線、波形）。支援 RectMask2D 裁切，所以可以放在捲動框裡。
/// 用法：AddComponent&lt;UIChart&gt;() 後呼叫 SetSpec(spec)。
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class UIChart : MaskableGraphic
{
    public TMP_FontAsset font;
    public float lineWidth = 4f;
    public Color gridColor = new Color(1f, 1f, 1f, 0.07f);
    public Color axisColor = new Color(1f, 1f, 1f, 0.45f);
    public Color tickColor = new Color32(198, 169, 125, 255);
    public Color titleColor = new Color32(245, 228, 194, 255);
    public Color guideColor = new Color32(207, 151, 56, 255);
    public Color markerColor = new Color32(184, 111, 108, 255);
    public bool compactLayout;

    static readonly Color[] Palette =
    {
        new Color32(230, 174, 87, 255),   // 金色
        new Color32(118, 145, 85, 255),   // 綠
        new Color32(154, 112, 96, 255),  // 紫
        new Color32(194, 117, 54, 255),   // 橘
        new Color32(105, 137, 132, 255),   // 青
        new Color32(178, 81, 63, 255),  // 紅
    };

    float PadL => compactLayout ? 82f : 92f;
    float PadR => compactLayout ? 48f : 120f;
    float PadT => compactLayout ? 20f : 92f;
    float PadB => compactLayout ? 46f : 76f;

    ChartSpec spec;
    float xMin, xMax, yMin, yMax, xStep, yStep;
    Vector2 builtSize;
    readonly List<GameObject> labels = new List<GameObject>();
    readonly List<int> trendTicks = new List<int>();
    System.Func<int, string> trendLabel;
    Color trendColor;
    bool percentAxis;

    public void SetSpec(ChartSpec s)
    {
        trendLabel = null;
        percentAxis = false;
        spec = s;
        ComputeBounds();
        builtSize = Vector2.zero;
        SetVerticesDirty();
    }

    // 做題紀錄的橫軸只標整次作答或整天，固定包含起點與終點。
    internal void SetTrend(List<Vector2> points, Color stroke, bool percent, System.Func<int, string> label)
    {
        if (points == null || points.Count == 0) throw new System.ArgumentException(nameof(points));
        spec = new ChartSpec();
        spec.series.Add(new ChartSpec.Series { points = points });
        trendLabel = label;
        trendColor = stroke;
        percentAxis = percent;

        int first = Mathf.RoundToInt(points[0].x);
        int last = Mathf.RoundToInt(points[points.Count - 1].x);
        xMin = first == last ? first - 0.5f : first;
        xMax = first == last ? last + 0.5f : last;
        trendTicks.Clear();
        int intervals = Mathf.Min(4, last - first);
        trendTicks.Add(first);
        for (int i = 1; i <= intervals; i++)
            trendTicks.Add(first + Mathf.RoundToInt((last - first) * i / (float)intervals));

        float peak = 1f;
        foreach (Vector2 p in points) peak = Mathf.Max(peak, p.y);
        yMin = 0f;
        yStep = percent ? 25f : Mathf.Ceil(peak / 4f);
        yMax = percent ? 100f : Mathf.Ceil(peak / yStep) * yStep;
        builtSize = Vector2.zero;
        SetVerticesDirty();
    }

    IEnumerable<float> XTicks()
    {
        if (trendLabel != null)
        {
            foreach (int tick in trendTicks) yield return tick;
            yield break;
        }
        for (float x = xMin; x <= xMax + xStep * 0.01f; x += xStep) yield return x;
    }

    void Update()
    {
        if (spec == null) return;
        Vector2 size = rectTransform.rect.size;
        if (size.x > 10f && size.y > 10f && (size - builtSize).sqrMagnitude > 1f)
        {
            builtSize = size;
            BuildLabels();
            SetVerticesDirty();
        }
    }

    // ---------------- 範圍與刻度 ----------------

    void ComputeBounds()
    {
        if (spec == null) return;
        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
        System.Action<Vector2> add = v =>
        {
            x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x);
            y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
        };
        foreach (var s in spec.series) foreach (var v in s.points) add(v);
        foreach (var s in spec.guides) foreach (var v in s.points) add(v);
        foreach (var m in spec.markers) add(m.pos);

        // 原點盡量放進圖裡（看得到座標軸）
        x0 = Mathf.Min(x0, 0f); y0 = Mathf.Min(y0, 0f);
        x1 = Mathf.Max(x1, 0f); y1 = Mathf.Max(y1, 0f);
        if (x1 - x0 < 1e-6f) { x0 -= 1; x1 += 1; }
        if (y1 - y0 < 1e-6f) { y0 -= 1; y1 += 1; }
        y1 += (y1 - y0) * 0.06f;

        xStep = NiceStep((x1 - x0) / 6f);
        yStep = NiceStep((y1 - y0) / 5f);
        xMin = Mathf.Floor(x0 / xStep + 1e-4f) * xStep;
        xMax = Mathf.Ceil(x1 / xStep - 1e-4f) * xStep;
        yMin = Mathf.Floor(y0 / yStep + 1e-4f) * yStep;
        yMax = Mathf.Ceil(y1 / yStep - 1e-4f) * yStep;
    }

    static float NiceStep(float raw)
    {
        if (raw <= 0f) return 1f;
        float mag = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(raw)));
        float n = raw / mag;
        float nice = n < 1.5f ? 1f : n < 3f ? 2f : n < 7f ? 5f : 10f;
        return nice * mag;
    }

    Rect PlotRect()
    {
        Rect r = rectTransform.rect;
        return new Rect(r.xMin + PadL, r.yMin + PadB, Mathf.Max(10f, r.width - PadL - PadR), Mathf.Max(10f, r.height - PadT - PadB));
    }

    Vector2 Map(Vector2 v, Rect pr)
    {
        return new Vector2(
            pr.xMin + (v.x - xMin) / (xMax - xMin) * pr.width,
            pr.yMin + (v.y - yMin) / (yMax - yMin) * pr.height);
    }

    // ---------------- 繪圖 ----------------

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (spec == null) return;
        Rect pr = PlotRect();

        // 格線
        foreach (float x in XTicks())
            Line(vh, Map(new Vector2(x, yMin), pr), Map(new Vector2(x, yMax), pr), 1.5f, gridColor);
        for (float y = yMin; y <= yMax + yStep * 0.01f; y += yStep)
            Line(vh, Map(new Vector2(xMin, y), pr), Map(new Vector2(xMax, y), pr), 1.5f, gridColor);

        // 座標軸（通過原點）
        float ax = trendLabel != null ? xMin : Mathf.Clamp(0f, xMin, xMax);
        float ay = Mathf.Clamp(0f, yMin, yMax);
        Line(vh, Map(new Vector2(xMin, ay), pr), Map(new Vector2(xMax, ay), pr), 2.5f, axisColor);
        Line(vh, Map(new Vector2(ax, yMin), pr), Map(new Vector2(ax, yMax), pr), 2.5f, axisColor);

        // 輔助線（虛線）
        foreach (var g in spec.guides) Polyline(vh, g.points, pr, 3f, guideColor, true);

        // 曲線
        for (int i = 0; i < spec.series.Count; i++)
        {
            var series = spec.series[i];
            Color stroke = trendLabel != null ? trendColor : Palette[i % Palette.Length];
            Polyline(vh, series.points, pr, lineWidth, stroke, series.dashed);
            if (trendLabel == null) continue;
            // 單日、單題也有可見的資料點。
            for (int j = 0; j < series.points.Count; j++)
                if (xMax - xMin <= 12 || j == series.points.Count - 1)
                    Disc(vh, Map(series.points[j], pr), 6f, stroke);
        }

        // 標記點
        foreach (var m in spec.markers)
        {
            Vector2 c = Map(m.pos, pr);
            Disc(vh, c, 9f, new Color(0.20f, 0.13f, 0.075f, 1f));
            Disc(vh, c, 6.5f, markerColor);
        }
    }

    void Polyline(VertexHelper vh, List<Vector2> pts, Rect pr, float w, Color col, bool dashed)
    {
        if (pts.Count < 2) return;
        var mapped = new List<Vector2>(pts.Count);
        foreach (var p in pts) mapped.Add(Map(p, pr));

        if (!dashed)
        {
            for (int i = 0; i < mapped.Count - 1; i++)
            {
                Line(vh, mapped[i], mapped[i + 1], w, col);
                if (i > 0) Disc(vh, mapped[i], w * 0.5f, col); // 圓角接點
            }
            return;
        }

        const float dash = 14f, gap = 9f, cycle = dash + gap;
        float phase = 0f; // 沿著線走了多遠（用來讓虛線在轉折處連續）
        for (int i = 0; i < mapped.Count - 1; i++)
        {
            Vector2 a = mapped[i], b = mapped[i + 1];
            float len = Vector2.Distance(a, b), pos = 0f;
            if (len < 1e-4f) continue;
            Vector2 dir = (b - a) / len;
            while (pos < len)
            {
                float inCycle = phase % cycle;
                bool on = inCycle < dash;
                float end = Mathf.Min(len, pos + (on ? dash - inCycle : cycle - inCycle));
                if (on) Line(vh, a + dir * pos, a + dir * end, w, col);
                phase += end - pos;
                pos = end;
            }
        }
    }

    void Line(VertexHelper vh, Vector2 a, Vector2 b, float w, Color col)
    {
        Vector2 d = b - a;
        if (d.sqrMagnitude < 1e-6f) return;
        Vector2 n = new Vector2(-d.y, d.x).normalized * (w * 0.5f);
        int i = vh.currentVertCount;
        AddVert(vh, a - n, col); AddVert(vh, a + n, col); AddVert(vh, b + n, col); AddVert(vh, b - n, col);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    void Disc(VertexHelper vh, Vector2 c, float r, Color col)
    {
        const int seg = 14;
        int start = vh.currentVertCount;
        AddVert(vh, c, col);
        for (int k = 0; k <= seg; k++)
        {
            float ang = k * Mathf.PI * 2f / seg;
            AddVert(vh, c + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * r, col);
        }
        for (int k = 1; k <= seg; k++) vh.AddTriangle(start, start + k, start + k + 1);
    }

    static void AddVert(VertexHelper vh, Vector2 p, Color col)
    {
        var v = UIVertex.simpleVert;
        v.position = p;
        v.color = col;
        vh.AddVert(v);
    }

    // ---------------- 文字 ----------------

    void BuildLabels()
    {
        foreach (var g in labels) if (g != null) Destroy(g);
        labels.Clear();

        Rect r = rectTransform.rect;
        Rect pr = PlotRect();

        Label(spec.title, new Vector2(r.xMin + 24f, r.yMax - 18f), new Vector2(0, 1), 30f, titleColor, true, r.width - 48f);
        if (!string.IsNullOrEmpty(spec.yLabel))
            Label(spec.yLabel, new Vector2(pr.xMin - 8f, pr.yMax + 12f), new Vector2(0, 0), 22f, tickColor, false, 400f);
        if (!string.IsNullOrEmpty(spec.xLabel))
            Label(spec.xLabel, new Vector2(pr.xMax, pr.yMin - 40f), new Vector2(1, 1), 22f, tickColor, false, 400f);

        string xf = Fmt(xStep), yf = Fmt(yStep);
        float tickSize = trendLabel == null ? 20f : 22f;
        foreach (float x in XTicks())
        {
            string value = trendLabel != null ? trendLabel((int)x) : Clean(x).ToString(xf, CultureInfo.InvariantCulture);
            Label(value, Map(new Vector2(x, yMin), pr) + new Vector2(0, -10f), new Vector2(0.5f, 1), tickSize, tickColor, false, 120f);
        }
        for (float y = yMin; y <= yMax + yStep * 0.01f; y += yStep)
            Label(Clean(y).ToString(yf, CultureInfo.InvariantCulture) + (percentAxis ? "%" : ""), Map(new Vector2(xMin, y), pr) + new Vector2(-12f, 0), new Vector2(1, 0.5f), tickSize, tickColor, false, 120f);

        // 多條曲線：名稱標在曲線尾端
        bool many = spec.series.Count + spec.guides.Count > 1;
        for (int i = 0; i < spec.series.Count; i++)
        {
            var s = spec.series[i];
            if (!(many || s.labelAtEnd) || string.IsNullOrEmpty(s.name)) continue;
            Vector2 end = Map(s.points[s.points.Count - 1], pr);
            Label(s.name, end + new Vector2(8f, 0f), new Vector2(0, 0.5f), 20f, Palette[i % Palette.Length], true, PadR + 40f);
        }
        foreach (var g in spec.guides)
        {
            if (string.IsNullOrEmpty(g.name)) continue;
            int gi = Mathf.Clamp(Mathf.RoundToInt((g.points.Count - 1) * 0.14f), 0, g.points.Count - 1);
            Vector2 mid = g.points.Count == 2
                ? Vector2.Lerp(Map(g.points[0], pr), Map(g.points[1], pr), 0.14f)   // 標在線的開頭附近，避開中間的工作點
                : Map(g.points[gi], pr);
            Label(g.name, mid + new Vector2(10f, 8f), new Vector2(0, 0), 20f, guideColor, true, 200f);
        }
        foreach (var m in spec.markers)
        {
            if (string.IsNullOrEmpty(m.label)) continue;
            Vector2 c = Map(m.pos, pr);
            bool right = c.x < pr.center.x;
            Label(m.label, c + new Vector2(right ? 12f : -12f, 12f), new Vector2(right ? 0 : 1, 0), 21f, markerColor, true, 260f);
        }
    }

    void Label(string text, Vector2 localPos, Vector2 pivot, float size, Color col, bool bold, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return;
        var go = new GameObject("Label", typeof(RectTransform));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.anchorMin = rt.anchorMax = rectTransform.pivot;
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(maxWidth, size * 1.4f);
        rt.anchoredPosition = localPos;
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = col;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.enableWordWrapping = false;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        t.alignment = pivot.x < 0.25f ? TextAlignmentOptions.Left : pivot.x > 0.75f ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
        if (pivot.y > 0.75f) t.verticalAlignment = VerticalAlignmentOptions.Top;
        else if (pivot.y < 0.25f) t.verticalAlignment = VerticalAlignmentOptions.Bottom;
        else t.verticalAlignment = VerticalAlignmentOptions.Middle;
        labels.Add(go);
    }

    static string Fmt(float step)
    {
        if (step >= 1f) return "0";
        if (step >= 0.1f) return "0.0";
        if (step >= 0.01f) return "0.00";
        return "0.###";
    }

    static float Clean(float v) { return Mathf.Abs(v) < 1e-5f ? 0f : v; }
}
