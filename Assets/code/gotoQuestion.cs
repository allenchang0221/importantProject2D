using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

public class gotoQuestion : MonoBehaviour
{
    GameObject button;
    // Start is called before the first frame update
    void Start()
    {
        button = GameObject.Find("hunt");
        monsters = GameObject.FindGameObjectsWithTag("monster").ToList();
        if (button != null) button.SetActive(false);   // 靠近怪物才顯示（用顯示/隱藏，不再搬到畫面外，任何解析度都正確）
    }
    int beHunted = 0;
    List<GameObject> monsters;
    // Update is called once per frame
    void Update()
    {
        if (button == null) return;
        bool near = false;
        Vector2 me = transform.position;
        for (int i = 0; i < createMonster.monstersPos.Count; i++)
        {
            if ((createMonster.monstersPos[i] - me).magnitude < 0.5f)
            {
                beHunted = i;
                near = true;
                break;
            }
        }
        if (button.activeSelf != near) button.SetActive(near);
    }
    public void hunt()
    {
        if (InfinitePracticeMode.Coins < InfinitePracticeMode.MinimumCoinsToCaptureMonster)
        {
            InfinitePracticeMode.ReturnToClassroomForInsufficientFunds();
            return;
        }

        Vector2 huntReturnPosition = GameObject.Find("player").transform.position;
        playerControl.playerPos = huntReturnPosition;

        // 記住這次挑戰的是哪一隻怪獸，答對後放進背包
        Sprite[] sprites = Resources.LoadAll<Sprite>("monsterImage");
        backpack.pendingMonster = sprites.Length > 0
            ? createMonster.SpriteFor(createMonster.monstersPos[beHunted], sprites).name
            : null;

        InfinitePracticeMode.BeginOutdoorHunt(backpack.pendingMonster, huntReturnPosition);
        createMonster.monstersPos.RemoveAt(beHunted);
        SceneManager.LoadScene("question");
    }
}
