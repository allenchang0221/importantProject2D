using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public class createMonster : MonoBehaviour
{
    public GameObject monster;

    [Header("晃動設定")]
    public float swayAmplitude = 0.125f;   // 左右晃動幅度（單位：世界座標）
    public float swaySpeed = 8f;         // 晃動速度

    public static List<Vector2> monstersPos = new List<Vector2>();

    [Header("亮點顯示")]
    [Tooltip("勾選後怪物只顯示成發光的亮點（靠近也不會現出本體）")]
    public bool showAsGlowDot = true;
    [Tooltip("玩家距離多近時現出怪物本體（世界座標單位）；0 = 永遠不現出，一直是亮點")]
    public float revealDistance = 0f;
    public Color dotColor = new Color(1f, 0.95f, 0.45f, 1f);
    [Tooltip("亮點直徑（世界座標單位）")]
    public float dotSize = 0.9f;
    public float pulseSpeed = 3f;

    Transform player;
    static Sprite glowSprite;

    // 記錄每隻怪物的物件、原始位置、相位與速度
    private class MonsterSway
    {
        public Transform tf;
        public Vector2 basePos;
        public float phase;
        public float speedMul;
        public SpriteRenderer body;
        public SpriteRenderer dot;
    }
    private List<MonsterSway> monsters = new List<MonsterSway>();

    // 依位置決定怪獸圖片（gotoQuestion 也用這個來知道抓到的是哪一隻）
    public static Sprite SpriteFor(Vector2 pos, Sprite[] sprites)
    {
        return sprites[(int)Mathf.Abs(pos.x * pos.y * 100) % sprites.Length];
    }

    void Start()
    {
        Application.targetFrameRate = 60;

        while (monstersPos.Count < 5)
        {
            float side = Random.value < 0.5f ? -1f : 1f;
            float x = side * Random.Range(10f, 25f);
            float y = Random.Range(-5f, 5f);
            monstersPos.Add(new Vector2(x, y));
        }

        var playerGO = GameObject.Find("player");
        if (playerGO != null) player = playerGO.transform;

        // 圖片只載入一次
        Sprite[] sprites = Resources.LoadAll<Sprite>("monsterImage");

        foreach (var pos in monstersPos)
        {
            GameObject copy = Instantiate(monster);
            copy.transform.position = pos;
            copy.GetComponent<SpriteRenderer>().sprite = SpriteFor(pos, sprites);

            var body = copy.GetComponent<SpriteRenderer>();
            SpriteRenderer dot = null;
            if (showAsGlowDot)
            {
                var dotGO = new GameObject("glowDot");
                dotGO.transform.SetParent(copy.transform, false);
                float parentScale = Mathf.Max(0.0001f, copy.transform.lossyScale.x);
                dotGO.transform.localScale = Vector3.one * (dotSize / parentScale);
                dot = dotGO.AddComponent<SpriteRenderer>();
                dot.sprite = GetGlowSprite();
                dot.color = dotColor;
                dot.sortingLayerID = body.sortingLayerID;
                dot.sortingOrder = body.sortingOrder + 1;
            }

            monsters.Add(new MonsterSway
            {
                tf = copy.transform,
                basePos = pos,
                phase = Random.Range(0f, Mathf.PI * 2f),   // 每隻起始點不同
                speedMul = Random.Range(0.8f, 1.2f),       // 每隻速度略有差異
                body = body,
                dot = dot
            });
        }
    }

    void Update()
    {
        float t = Time.time;
        for (int i = monsters.Count - 1; i >= 0; i--)
        {
            var m = monsters[i];
            if (m.tf == null)            // 怪物被 Destroy 了就移除
            {
                monsters.RemoveAt(i);
                continue;
            }
            float offsetX = Mathf.Sin(t * swaySpeed * m.speedMul + m.phase) * swayAmplitude;
            m.tf.position = new Vector3(m.basePos.x + offsetX, m.basePos.y, m.tf.position.z);

            // 亮點：離玩家遠時只顯示閃爍的亮點，靠近才現出怪物
            if (m.dot != null)
            {
                bool near = player != null &&
                    ((Vector2)player.position - (Vector2)m.tf.position).magnitude < revealDistance;
                m.body.enabled = near;
                m.dot.enabled = !near;
                if (!near)
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(t * pulseSpeed * m.speedMul + m.phase);
                    Color c = dotColor;
                    c.a = Mathf.Lerp(0.55f, 1f, pulse);
                    m.dot.color = c;
                    float parentScale = Mathf.Max(0.0001f, m.tf.lossyScale.x);
                    m.dot.transform.localScale = Vector3.one * (dotSize * Mathf.Lerp(0.85f, 1.15f, pulse) / parentScale);
                }
            }
        }
    }

    // 程式產生一張中心亮、邊緣漸淡的圓形光點圖
    static Sprite GetGlowSprite()
    {
        if (glowSprite != null) return glowSprite;
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float r = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - r, y + 0.5f - r).magnitude / r;   // 0 中心 ~ 1 邊緣
                float core = Mathf.Clamp01(1f - d / 0.35f);                        // 白色核心
                float glow = Mathf.Pow(Mathf.Clamp01(1f - d), 2f);                 // 外圈光暈
                float a = Mathf.Clamp01(core + glow * 0.85f);
                float w = Mathf.Lerp(1f, 0.85f, d);
                px[y * size + x] = new Color(w + core * (1f - w), w + core * (1f - w), w + core * (1f - w), a);
            }
        tex.SetPixels(px);
        tex.Apply();
        glowSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return glowSprite;
    }
}
