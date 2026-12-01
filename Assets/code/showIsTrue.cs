using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class showIsTrue : MonoBehaviour
{
    public TextMeshProUGUI text;
    // Start is called before the first frame update
    void Start()
    {
        bool isCorrect = showImage.correct == showImage.ans;
        text.text = isCorrect.ToString();

        // 答對：把剛才挑戰的怪獸放進背包
        if (isCorrect && backpack.pendingMonster != null)
        {
            backpack.Add(backpack.pendingMonster);
        }
        backpack.pendingMonster = null;
    }

    // Update is called once per frame
    void Update()
    {
        if (Input.GetMouseButtonUp(0))
        {
            SceneManager.LoadScene("outDoor");
        }
    }
}
