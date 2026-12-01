using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 解析 Gemini 回傳的 ```chart {...}``` 區塊，轉成可以畫的資料。
/// 常見元件的特性曲線用公式產生（形狀正確），Gemini 只需要給參數。
///
/// 支援的 type：
///   diode            params: vf(0.7), i_max_ma(20), vbr(可省略，崩潰電壓大小)
///   zener            params: vz(5.1), vf(0.7), i_max_ma(20)
///   bjt_output       params: ib_ua([10,20,30,40]), beta(100), vce_max(12), vcc, rc_kohm（給了就畫負載線）
///   jfet_transfer    params: idss_ma(10), vp(-4)
///   emosfet_transfer params: vt(2), k(0.5 mA/V²), vgs_max
///   dmosfet_transfer params: idss_ma(8), vp(-4), vgs_max(2)
///   rc_charge / rc_discharge params: tau_ms(1), v(5)
///   waveform         params: shape(sine|halfwave|fullwave|square|triangle), vp(10), cycles(2), show_input(true/false)
///   custom           series: [{name, points:[[x,y],...]}]
/// 共通欄位：title, x_label, y_label, lines:[{name, from:[x,y], to:[x,y]}], points:[{label, x, y}]
/// </summary>
public class ChartSpec
{
    public class Series
    {
        public string name = "";
        public List<Vector2> points = new List<Vector2>();
        public bool dashed;
        public bool labelAtEnd;
        public bool isTemplate;   // 公式模板自動產生的
    }

    public class Marker
    {
        public string label = "";
        public Vector2 pos;
    }

    public string title = "";
    public string xLabel = "";
    public string yLabel = "";
    public List<Series> series = new List<Series>();
    public List<Series> guides = new List<Series>();   // 虛線：負載線、輸入波形等
    public List<Marker> markers = new List<Marker>();

    const int MaxPointsPerSeries = 400;

    public static ChartSpec Parse(string json)
    {
        try
        {
            JObject o = JObject.Parse(json.Trim());
            var s = new ChartSpec();
            string type = (Str(o, "type") ?? "custom").Trim().ToLowerInvariant();
            JObject p = o["params"] as JObject ?? new JObject();

            switch (type)
            {
                case "diode": Diode(s, p, false); break;
                case "zener": Diode(s, p, true); break;
                case "bjt_output": BjtOutput(s, p); break;
                case "jfet_transfer": JfetTransfer(s, p); break;
                case "emosfet_transfer": EMosfetTransfer(s, p); break;
                case "dmosfet_transfer": DMosfetTransfer(s, p); break;
                case "rc_charge": Rc(s, p, true); break;
                case "rc_discharge": Rc(s, p, false); break;
                case "waveform": Waveform(s, p); break;
            }

            if (o["series"] is JArray arr)
            {
                foreach (JToken t in arr)
                {
                    if (!(t is JObject so)) continue;
                    var cs = new Series { name = Str(so, "name") ?? "", labelAtEnd = true };
                    ReadPoints(so["points"], cs.points);
                    if (cs.points.Count >= 2) s.series.Add(cs);
                }
            }

            if (o["lines"] is JArray lines)
            {
                foreach (JToken t in lines)
                {
                    if (!(t is JObject lo)) continue;
                    var g = new Series { name = Str(lo, "name") ?? "", dashed = true, labelAtEnd = true };
                    Vector2 a, b;
                    if (TryVec(lo["from"], out a) && TryVec(lo["to"], out b)) { g.points.Add(a); g.points.Add(b); }
                    else ReadPoints(lo["points"], g.points);
                    if (g.points.Count >= 2) s.guides.Add(g);
                }
            }

            // Gemini 自己給了負載線時，拿掉模板自動產生的那條，避免重疊
            if (s.guides.Exists(g => !g.isTemplate && g.name.Contains("負載")))
                s.guides.RemoveAll(g => g.isTemplate && g.name.Contains("負載"));

            if (o["points"] is JArray pts)
            {
                foreach (JToken t in pts)
                {
                    if (!(t is JObject po)) continue;
                    float x = F(po, "x", float.NaN), y = F(po, "y", float.NaN);
                    if (Finite(x) && Finite(y))
                        s.markers.Add(new Marker { label = Str(po, "label") ?? "", pos = new Vector2(x, y) });
                }
            }

            // 文字欄位（Gemini 有給就覆蓋預設值）
            s.title = Str(o, "title") ?? s.title;
            s.xLabel = Str(o, "x_label") ?? s.xLabel;
            s.yLabel = Str(o, "y_label") ?? s.yLabel;

            if (s.series.Count == 0 && s.guides.Count == 0) return null;
            return s;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Chart] 圖表資料解析失敗：" + e.Message);
            return null;
        }
    }

    // ---------------- 公式模板 ----------------

    static void Diode(ChartSpec s, JObject p, bool zener)
    {
        float vf = Mathf.Clamp(F(p, "vf", 0.7f), 0.1f, 5f);
        float imax = Mathf.Clamp(F(p, "i_max_ma", 20f), 0.1f, 10000f);
        float vbr = zener ? Mathf.Abs(F(p, "vz", F(p, "vbr", 5.1f))) : Mathf.Abs(F(p, "vbr", 0f));

        // I = Is(e^(v/a)-1)，讓 I(vf)=0.1·Imax、I(vf+0.12)=Imax
        float a = 0.12f / Mathf.Log(10f);
        double isat = imax / (Math.Exp((vf + 0.12) / a) - 1);
        Func<double, double> fwd = v => v <= 0 ? 0 : isat * (Math.Exp(v / a) - 1);

        float xmin = vbr > 0 ? -(vbr + 0.2f) : -Mathf.Max(1f, vf * 2f);
        float xmax = vf + 0.13f;
        var c = new Series { name = zener ? "稽納二極體" : "二極體" };
        int n = 240;
        for (int i = 0; i <= n; i++)
        {
            double v = xmin + (xmax - xmin) * i / n;
            double I;
            if (v >= 0) I = fwd(v);
            else
            {
                I = -0.01 * imax * (1 - Math.Exp(v / 0.15));           // 逆向漏電流（示意）
                if (vbr > 0) I -= fwd(-(v + vbr) + vf);                // 崩潰區
            }
            if (Math.Abs(I) > imax * 1.05) continue;
            c.points.Add(new Vector2((float)v, (float)I));
        }
        s.series.Add(c);
        s.markers.Add(new Marker { label = "Vγ≈" + Num(vf) + "V", pos = new Vector2(vf, (float)fwd(vf)) });
        if (vbr > 0) s.markers.Add(new Marker { label = (zener ? "-Vz≈-" : "-VBR≈-") + Num(vbr) + "V", pos = new Vector2(-vbr, (float)(-fwd(vf) - 0.01 * imax)) });

        s.title = zener ? "稽納二極體 I-V 特性曲線" : "二極體 I-V 特性曲線";
        s.xLabel = "V<sub>D</sub> (V)";
        s.yLabel = "I<sub>D</sub> (mA)";
    }

    static void BjtOutput(ChartSpec s, JObject p)
    {
        var ibs = new List<float>();
        if (p["ib_ua"] is JArray arr) foreach (JToken t in arr) { float v; if (TryF(t, out v) && v > 0) ibs.Add(v); }
        if (ibs.Count == 0) ibs.AddRange(new[] { 10f, 20f, 30f, 40f });
        if (ibs.Count > 6) ibs.RemoveRange(6, ibs.Count - 6);

        float beta = Mathf.Clamp(F(p, "beta", 100f), 5f, 1000f);
        float vcc = F(p, "vcc", 0f);
        float rc = F(p, "rc_kohm", 0f);
        float vmax = Mathf.Clamp(F(p, "vce_max", vcc > 0 ? vcc * 1.1f : 12f), 1f, 1000f);
        const float va = 120f; // 爾利電壓（讓曲線略為上斜）

        foreach (float ib in ibs)
        {
            var c = new Series { name = "I<sub>B</sub>=" + Num(ib) + "μA", labelAtEnd = true };
            int n = 120;
            for (int i = 0; i <= n; i++)
            {
                float v = vmax * i / n;
                float ic = beta * ib / 1000f * (1f - Mathf.Exp(-v / 0.25f)) * (1f + v / va);
                c.points.Add(new Vector2(v, ic));
            }
            s.series.Add(c);
        }

        if (vcc > 0 && rc > 0)
        {
            var load = new Series { name = "負載線", dashed = true, isTemplate = true };
            load.points.Add(new Vector2(0, vcc / rc));
            load.points.Add(new Vector2(vcc, 0));
            s.guides.Add(load);
        }

        s.title = "BJT 輸出特性曲線（共射極）";
        s.xLabel = "V<sub>CE</sub> (V)";
        s.yLabel = "I<sub>C</sub> (mA)";
    }

    static void JfetTransfer(ChartSpec s, JObject p)
    {
        float idss = Mathf.Abs(F(p, "idss_ma", 10f));
        float vp = F(p, "vp", -4f);
        if (Mathf.Abs(vp) < 0.05f) vp = -4f;
        var c = new Series { name = "JFET" };
        int n = 100;
        for (int i = 0; i <= n; i++)
        {
            float vgs = vp * (1f - (float)i / n);       // 從 VP 到 0
            float r = 1f - vgs / vp;
            c.points.Add(new Vector2(vgs, idss * r * r));
        }
        s.series.Add(c);
        s.markers.Add(new Marker { label = "I<sub>DSS</sub>=" + Num(idss) + "mA", pos = new Vector2(0, idss) });
        s.markers.Add(new Marker { label = "V<sub>P</sub>=" + Num(vp) + "V", pos = new Vector2(vp, 0) });
        s.title = "JFET 轉移特性曲線";
        s.xLabel = "V<sub>GS</sub> (V)";
        s.yLabel = "I<sub>D</sub> (mA)";
    }

    static void EMosfetTransfer(ChartSpec s, JObject p)
    {
        float vt = F(p, "vt", 2f);
        float k = Mathf.Abs(F(p, "k", 0.5f));
        float vmax = F(p, "vgs_max", vt > 0 ? vt * 3f : vt * 3f);
        if (Mathf.Approximately(vmax, vt)) vmax = vt + Mathf.Sign(vt == 0 ? 1 : vt) * 4f;
        var c = new Series { name = "E-MOSFET" };
        int n = 100;
        for (int i = 0; i <= n; i++)
        {
            float vgs = vmax * i / n;
            float over = vt >= 0 ? vgs - vt : vt - vgs;  // P 通道 VT 為負
            float id = over > 0 ? k * over * over : 0f;
            c.points.Add(new Vector2(vgs, id));
        }
        s.series.Add(c);
        s.markers.Add(new Marker { label = "V<sub>T</sub>=" + Num(vt) + "V", pos = new Vector2(vt, 0) });
        s.title = "增強型 MOSFET 轉移特性曲線";
        s.xLabel = "V<sub>GS</sub> (V)";
        s.yLabel = "I<sub>D</sub> (mA)";
    }

    static void DMosfetTransfer(ChartSpec s, JObject p)
    {
        float idss = Mathf.Abs(F(p, "idss_ma", 8f));
        float vp = F(p, "vp", -4f);
        if (Mathf.Abs(vp) < 0.05f) vp = -4f;
        float vmax = F(p, "vgs_max", -vp * 0.5f);
        var c = new Series { name = "D-MOSFET" };
        int n = 120;
        for (int i = 0; i <= n; i++)
        {
            float vgs = Mathf.Lerp(vp, vmax, (float)i / n);
            float r = 1f - vgs / vp;
            c.points.Add(new Vector2(vgs, idss * r * r));
        }
        s.series.Add(c);
        s.markers.Add(new Marker { label = "I<sub>DSS</sub>=" + Num(idss) + "mA", pos = new Vector2(0, idss) });
        s.markers.Add(new Marker { label = "V<sub>P</sub>=" + Num(vp) + "V", pos = new Vector2(vp, 0) });
        s.title = "空乏型 MOSFET 轉移特性曲線";
        s.xLabel = "V<sub>GS</sub> (V)";
        s.yLabel = "I<sub>D</sub> (mA)";
    }

    static void Rc(ChartSpec s, JObject p, bool charge)
    {
        float tau = Mathf.Abs(F(p, "tau_ms", 1f));
        if (tau <= 0) tau = 1f;
        float v = F(p, "v", 5f);
        var c = new Series { name = charge ? "充電" : "放電" };
        int n = 120;
        for (int i = 0; i <= n; i++)
        {
            float t = 5f * tau * i / n;
            float e = Mathf.Exp(-t / tau);
            c.points.Add(new Vector2(t, charge ? v * (1 - e) : v * e));
        }
        s.series.Add(c);
        float at = charge ? v * 0.632f : v * 0.368f;
        s.markers.Add(new Marker { label = "t=τ（" + (charge ? "63.2%" : "36.8%") + "）", pos = new Vector2(tau, at) });
        s.title = charge ? "RC 電路充電曲線" : "RC 電路放電曲線";
        s.xLabel = "t (ms)";
        s.yLabel = "v<sub>C</sub> (V)";
    }

    static void Waveform(ChartSpec s, JObject p)
    {
        string shape = (Str(p, "shape") ?? "sine").ToLowerInvariant();
        float vp = F(p, "vp", 10f);
        float cycles = Mathf.Clamp(F(p, "cycles", 2f), 0.5f, 6f);
        bool showInput = shape == "halfwave" || shape == "fullwave";
        if (p["show_input"] != null && p["show_input"].Type == JTokenType.Boolean) showInput = (bool)p["show_input"];

        int n = Mathf.RoundToInt(120 * cycles);
        var c = new Series { name = "輸出" };
        var input = new Series { name = "輸入", dashed = true };
        for (int i = 0; i <= n; i++)
        {
            float t = cycles * i / n;                    // 單位：週期
            float ph = t * 2f * Mathf.PI;
            float sine = vp * Mathf.Sin(ph);
            float y;
            switch (shape)
            {
                case "halfwave": y = Mathf.Max(0, sine); break;
                case "fullwave": y = Mathf.Abs(sine); break;
                case "square": y = (t % 1f) < 0.5f ? vp : -vp; break;
                case "triangle": { float f = t % 1f; y = vp * (f < 0.25f ? 4 * f : f < 0.75f ? 2 - 4 * f : 4 * f - 4); break; }
                default: y = sine; break;
            }
            c.points.Add(new Vector2(t, y));
            input.points.Add(new Vector2(t, sine));
        }
        if (shape == "sine") c.name = "v(t)";
        s.series.Add(c);
        if (showInput && shape != "sine") s.guides.Add(input);

        switch (shape)
        {
            case "halfwave": s.title = "半波整流輸出波形"; break;
            case "fullwave": s.title = "全波整流輸出波形"; break;
            case "square": s.title = "方波"; break;
            case "triangle": s.title = "三角波"; break;
            default: s.title = "正弦波"; break;
        }
        s.xLabel = "t（週期）";
        s.yLabel = "v (V)";
    }

    // ---------------- 工具 ----------------

    static string Str(JObject o, string key)
    {
        JToken t = o[key];
        if (t == null || t.Type == JTokenType.Null) return null;
        string v = t.ToString().Trim();
        return v.Length == 0 ? null : v;
    }

    static float F(JObject o, string key, float def)
    {
        float v;
        return TryF(o[key], out v) ? v : def;
    }

    static bool TryF(JToken t, out float v)
    {
        v = 0;
        if (t == null) return false;
        if (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) { v = t.Value<float>(); return Finite(v); }
        if (t.Type == JTokenType.String)
            return float.TryParse(t.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && Finite(v);
        return false;
    }

    static bool TryVec(JToken t, out Vector2 v)
    {
        v = Vector2.zero;
        if (t is JArray a && a.Count >= 2)
        {
            float x, y;
            if (TryF(a[0], out x) && TryF(a[1], out y)) { v = new Vector2(x, y); return true; }
        }
        if (t is JObject o)
        {
            float x = F(o, "x", float.NaN), y = F(o, "y", float.NaN);
            if (Finite(x) && Finite(y)) { v = new Vector2(x, y); return true; }
        }
        return false;
    }

    static void ReadPoints(JToken t, List<Vector2> list)
    {
        if (!(t is JArray arr)) return;
        foreach (JToken e in arr)
        {
            Vector2 v;
            if (TryVec(e, out v)) list.Add(v);
            if (list.Count >= MaxPointsPerSeries) break;
        }
    }

    static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f) && Mathf.Abs(f) < 1e7f; }

    public static string Num(float v)
    {
        return v.ToString(Mathf.Abs(v) >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture);
    }
}
