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

    // 記錄每隻怪物的物件、原始位置、相位與速度
    private class MonsterSway
    {
        public Transform tf;
        public Vector2 basePos;
        public float phase;
        public float speedMul;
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

        // 圖片只載入一次
        Sprite[] sprites = Resources.LoadAll<Sprite>("monsterImage");

        foreach (var pos in monstersPos)
        {
            GameObject copy = Instantiate(monster);
            copy.transform.position = pos;
            copy.GetComponent<SpriteRenderer>().sprite = SpriteFor(pos, sprites);

            monsters.Add(new MonsterSway
            {
                tf = copy.transform,
                basePos = pos,
                phase = Random.Range(0f, Mathf.PI * 2f),   // 每隻起始點不同
                speedMul = Random.Range(0.8f, 1.2f)        // 每隻速度略有差異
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
        }
    }
}