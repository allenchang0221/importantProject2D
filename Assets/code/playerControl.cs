using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;

public class playerControl : MonoBehaviour
{
    Rigidbody2D rigidbody2D;
    public static Vector2 playerPos = new Vector2(0, 0);
    public bool isTalking = false;
    public GameObject camera, mainNPC, textBox, textBoxContainGameObject;
    public Transform canvasTranform;
    TextMeshProUGUI textBoxContain, textBoxContainControl = null;
    GameObject controlNPC = null, controlTextBox;
    Animator animator;
    int idx = 0;
    bool dialogAuto = false;
    string[] data;
    // Start is called before the first frame update
    void Start()
    {
        Application.targetFrameRate = 60;
        textBoxContain = textBoxContainGameObject.GetComponent<TextMeshProUGUI>();
        transform.position = new Vector2(playerPos.x,playerPos.y);
        Debug.Log(playerPos);
        rigidbody2D = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();
        Input.imeCompositionMode = IMECompositionMode.Off;
        // 用 Resources 讀對話（手機 / 打包後也讀得到）
        TextAsset dialogAsset = Resources.Load<TextAsset>("beginDialog");
        string dialogText = dialogAsset != null ? dialogAsset.text : File.ReadAllText(Path.Combine(Application.dataPath, "Resources/beginDialog.txt"));
        data = dialogText.Replace("\r", "").Split("\n", StringSplitOptions.RemoveEmptyEntries);

        if (SceneManager.GetActiveScene().name == "home")
            gameObject.AddComponent<statueAdvisor>();
    }
    int clock = 0, subStringIdx = 0;
    // Update is called once per frame
    void Update()
    {
        if (studyGuard.IsBlocked) return;
        clock++;
        if (isTalking && controlNPC == null)
        {
            textBoxContainControl = Instantiate(textBoxContain, canvasTranform);
            textBoxContainControl.gameObject.SetActive(true);
            controlTextBox = Instantiate(textBox);
            controlNPC = Instantiate(mainNPC);
        }
        if (!isTalking)
        {
            idx = 0;
            try
            {
                Destroy(controlNPC);
                Destroy(textBoxContainControl.gameObject);
                Destroy(controlTextBox);
                controlNPC = null;
            }
            catch { }
        }
        else
        {
            textBoxContainControl.text = data[idx % data.Length].Substring(0, Math.Min(data[idx % data.Length].Length, subStringIdx));
        }
        if (controlNPC != null)
        {
            controlNPC.transform.position = playerPos + new Vector2(mainNPC.transform.position.x, mainNPC.transform.position.y);
            if (clock % 480 > 240)
            {
                controlNPC.transform.localScale = Vector3.one * 1.1f;
            }
            else
            {
                controlNPC.transform.localScale = Vector3.one;
            }
            if (subStringIdx - 1 > data[idx % data.Length].Length && (dialogAuto || Input.GetMouseButtonUp(0)))
            {
                idx++;
                subStringIdx = 0;
            }
            if (clock % 12 == 0)
            {
                subStringIdx++;
            }
        }
        camera.transform.position = new Vector3(transform.position.x, transform.position.y, camera.transform.position.z);
        if (!isTalking)
        {
            animator.speed = 1;
            Vector2 joy = touchJoystick.Direction;
            if (joy != Vector2.zero)
            {
                // 搖桿支援 360 度各方向自由移動，速度依推動幅度線性調整
                transform.Translate(joy.x / 15f, joy.y / 15f, 0);
                animator.speed = Mathf.Clamp(joy.magnitude, 0.4f, 1f);
            }
            else if (Input.GetKey(KeyCode.W))
            {
                transform.Translate(0, 1 / 15f, 0);
            }
            else if (Input.GetKey(KeyCode.A))
            {
                transform.Translate(-1 / 15f, 0, 0);
            }
            else if (Input.GetKey(KeyCode.S))
            {
                transform.Translate(0, -1 / 15f, 0);
            }
            else if (Input.GetKey(KeyCode.D))
            {
                transform.Translate(1 / 15f, 0, 0);
            }
            else
            {
                animator.speed = 0;
            }
        }
    }
}
