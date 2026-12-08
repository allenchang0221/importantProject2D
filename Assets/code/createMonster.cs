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

    [Header("數量與分布")]
    [Tooltip("場上維持的怪物數量（被抓走會補回）")]
    public int monsterCount = 14;
    [Tooltip("分布中心（主畫面門口附近）")]
    public Vector2 center = Vector2.zero;
    [Tooltip("離中心至少多遠，避免一出門就撞到")]
    public float innerRadius = 6f;
    [Tooltip("最外圈的水平 / 垂直半徑（地圖約 x ±31、y ±18）")]
    public float outerRadiusX = 24f;
    public float outerRadiusY = 14f;
    [Tooltip("怪物彼此最小間距，避免擠在一起")]
    public float minSpacing = 3.5f;
    [Tooltip("把一圈分成幾個方向區塊，新怪物優先放在怪物最少的方向，讓四周平均")]
    public int sectors = 8;

    [Header("亮點顯示")]
    [Tooltip("勾選後怪物只顯示成發光的亮點（靠近也不會現出本體）")]
    public bool showAsGlowDot = true;
    [Tooltip("玩家距離多近時現出怪物本體（世界座標單位）；0 = 永遠不現出，一直是亮點")]
    public float revealDistance = 0f;
    public Color dotColor = new Color(1f, 0.95f, 0.45f, 1f);
    [Tooltip("亮點直徑（世界座標單位）")]
    public float dotSize = 0.9f;
    public float pulseSpeed = 3f;

    [Tooltip("無邊界模式下，怪物離玩家太遠時會重新分布到玩家周圍（在畫面外生成）")]
    public bool followPlayerInInfiniteMap = true;
    [Tooltip("超過這個距離（世界座標）的怪物會被回收到玩家附近")]
    public float recycleDistance = 30f;

    Transform player;
    Sprite[] cachedSprites;
    static Sprite glowSprite;

    // 記錄每隻怪物的物件、原始位置、相位與速度
    private class MonsterSway
    {
        public int index;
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

        Vector2 spawnCenter = followPlayerInInfiniteMap ? playerControl.playerPos : center;

        // 若上次留下的怪物已經離玩家太遠，先清掉並重新在玩家周圍補滿
        if (followPlayerInInfiniteMap && monstersPos.Count > 0)
        {
            float maxSqr = recycleDistance * recycleDistance;
            for (int i = monstersPos.Count - 1; i >= 0; i--)
            {
                if ((spawnCenter - monstersPos[i]).sqrMagnitude > maxSqr)
                    monstersPos.RemoveAt(i);
            }
        }

        // 補滿怪物：環繞中心或玩家分布
        int guard = 0;
        while (monstersPos.Count < monsterCount && guard++ < monsterCount * 4)
            monstersPos.Add(NewMonsterPos(spawnCenter, innerRadius));

        var playerGO = GameObject.Find("player");
        if (playerGO != null) player = playerGO.transform;

        // 圖片只載入一次
        cachedSprites = Resources.LoadAll<Sprite>("monsterImage");

        for (int i = 0; i < monstersPos.Count; i++)
        {
            Vector2 pos = monstersPos[i];
            GameObject copy = Instantiate(monster);
            copy.transform.position = pos;
            var body = copy.GetComponent<SpriteRenderer>();
            body.sprite = SpriteFor(pos, cachedSprites);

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
                index = i,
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
        float recycleSqr = recycleDistance * recycleDistance;
        for (int i = monsters.Count - 1; i >= 0; i--)
        {
            var m = monsters[i];
            if (m.tf == null)            // 怪物被 Destroy 了就移除
            {
                monsters.RemoveAt(i);
                continue;
            }

            // 玩家走遠後，把畫面外太遠的怪物回收到玩家周圍（畫面外環狀區）
            if (followPlayerInInfiniteMap && player != null &&
                ((Vector2)player.position - m.basePos).sqrMagnitude > recycleSqr)
            {
                Vector2 newPos = NewMonsterPos(player.position, Mathf.Max(innerRadius, 15f), m.index);
                m.basePos = newPos;
                if (m.index >= 0 && m.index < monstersPos.Count)
                    monstersPos[m.index] = newPos;
                if (m.body != null && cachedSprites != null && cachedSprites.Length > 0)
                    m.body.sprite = SpriteFor(newPos, cachedSprites);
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


    // 產生一個新位置：選怪物最少的方向區塊，在內外圈之間取點，並和其他怪物保持距離
    Vector2 NewMonsterPos(Vector2 spawnCenter, float minRadius, int ignoreIndex = -1)
    {
        int sectorCount = Mathf.Max(1, sectors);
        int[] counts = new int[sectorCount];
        for (int i = 0; i < monstersPos.Count; i++)
        {
            if (i == ignoreIndex) continue;
            counts[SectorOf(monstersPos[i], spawnCenter, sectorCount)]++;
        }
        int min = counts.Min();
        var candidates = Enumerable.Range(0, sectorCount).Where(i => counts[i] == min).ToList();
        int sector = candidates[Random.Range(0, candidates.Count)];

        float sectorSize = Mathf.PI * 2f / sectorCount;
        Vector2 best = spawnCenter;
        float bestGap = -1f;
        for (int tries = 0; tries < 30; tries++)
        {
            float ang = (sector + Random.value) * sectorSize;
            // 面積均勻地在內外圈之間取半徑比例
            float rIn = Mathf.Clamp01(minRadius / Mathf.Max(0.01f, Mathf.Min(outerRadiusX, outerRadiusY)));
            float t = Mathf.Sqrt(Random.Range(rIn * rIn, 1f));
            Vector2 pos = spawnCenter + new Vector2(Mathf.Cos(ang) * outerRadiusX, Mathf.Sin(ang) * outerRadiusY) * t;

            float gap = float.MaxValue;
            for (int i = 0; i < monstersPos.Count; i++)
            {
                if (i == ignoreIndex) continue;
                gap = Mathf.Min(gap, (monstersPos[i] - pos).magnitude);
            }
            gap = Mathf.Min(gap, (spawnCenter - pos).magnitude + minSpacing - 2f); // 別生在玩家腳邊
            gap = Mathf.Min(gap, pos.magnitude + minSpacing - 2.5f);               // 別生在中心傳送門上
            if (gap >= minSpacing) return pos;
            if (gap > bestGap) { bestGap = gap; best = pos; }
        }
        return best;   // 太擠時退而求其次，選離大家最遠的點
    }

    int SectorOf(Vector2 p, Vector2 spawnCenter, int sectorCount)
    {
        Vector2 d = p - spawnCenter;
        float ang = Mathf.Atan2(d.y / Mathf.Max(0.01f, outerRadiusY), d.x / Mathf.Max(0.01f, outerRadiusX));
        if (ang < 0) ang += Mathf.PI * 2f;
        return Mathf.Clamp((int)(ang / (Mathf.PI * 2f / sectorCount)), 0, sectorCount - 1);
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
