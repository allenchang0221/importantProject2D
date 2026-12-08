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
            // 觸控搖桿：取比較大的那個方向（和鍵盤一樣一次只走上下左右其中一個方向）
            Vector2 joy = touchJoystick.Direction;
            bool jUp = false, jDown = false, jLeft = false, jRight = false;
            if (joy != Vector2.zero)
            {
                if (Mathf.Abs(joy.y) >= Mathf.Abs(joy.x)) { jUp = joy.y > 0; jDown = joy.y < 0; }
                else { jRight = joy.x > 0; jLeft = joy.x < 0; }
            }
            if (Input.GetKey(KeyCode.W) || jUp)
            {
                transform.Translate(0, 1 / 15f, 0);
                //rigidbody2D.AddForce(new Vector2(0, 1) * 50);
            }
            else if (Input.GetKey(KeyCode.A) || jLeft)
            {
                transform.Translate(-1 / 15f, 0, 0);
                //rigidbody2D.AddForce(new Vector2(-1, 0) * 50);
            }
            else if (Input.GetKey(KeyCode.S) || jDown)
            {
                transform.Translate(0, -1 / 15f, 0);
                //rigidbody2D.AddForce(new Vector2(0, -1) * 50);
            }
            else if (Input.GetKey(KeyCode.D) || jRight)
            {
                transform.Translate(1 / 15f, 0, 0);
                //rigidbody2D.AddForce(new Vector2(1, 0) * 50);
            }
            //if (rigidbody2D.totalForce.magnitude == 0)
            //{
            //    rigidbody2D.velocity *= 0f;
            //}
            else
            {
                //if(rigidbody2D.velocity.magnitude>0)
                //rigidbody2D.velocity = Vector2.zero;
                animator.speed = 0;
            }
        }
    }
}
