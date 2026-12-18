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
    Vector2 movementVelocity;
    int idx = 0;
    bool dialogAuto = false;
    string[] data;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void LockToLandscape()
    {
        Screen.autorotateToPortrait = false;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = true;
        Screen.autorotateToLandscapeRight = true;
        Screen.orientation = ScreenOrientation.AutoRotation;
    }

    // Start is called before the first frame update
    void Start()
    {
        Application.targetFrameRate = 60;
        textBoxContain = textBoxContainGameObject.GetComponent<TextMeshProUGUI>();
        transform.position = new Vector2(playerPos.x,playerPos.y);
        Debug.Log(playerPos);
        rigidbody2D = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();
        GameInput.SetImeEnabled(false);
        // 用 Resources 讀對話（手機 / 打包後也讀得到）
        TextAsset dialogAsset = Resources.Load<TextAsset>("beginDialog");
        string dialogText = dialogAsset != null ? dialogAsset.text : File.ReadAllText(Path.Combine(Application.dataPath, "Resources/beginDialog.txt"));
        data = dialogText.Replace("\r", "").Split("\n", StringSplitOptions.RemoveEmptyEntries);

        if (SceneManager.GetActiveScene().name == "home")
        {
            EnsureHomeWallColliders();
            gameObject.AddComponent<statueAdvisor>();
        }
    }

    void EnsureHomeWallColliders()
    {
        // home 場景的部分牆磚未配置碰撞器，補齊所有缺漏，避免角色從缺口穿牆。
        foreach (Transform tile in FindObjectsOfType<Transform>())
        {
            if (!tile.name.Contains("Wall") || tile.GetComponent<Collider2D>() != null)
                continue;

            tile.gameObject.AddComponent<BoxCollider2D>();
        }
    }

    int clock = 0, subStringIdx = 0;
    // Update is called once per frame
    void Update()
    {
        movementVelocity = Vector2.zero;
        if (studyGuard.IsBlocked || LanBattleMode.IsBlockingPlayer || homeSubjectSelector.IsNameDialogOpen || monsterBook.IsStamping || petSystem.IsPanelOpen || LeaderboardUI.IsPanelOpen) return;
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
            if (subStringIdx - 1 > data[idx % data.Length].Length && (dialogAuto || GameInput.PrimaryPointerReleasedThisFrame))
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
            Vector2 joyCon = JoyConSupport.ReadMoveDirection();
            if (joyCon.sqrMagnitude > joy.sqrMagnitude) joy = joyCon;
            if (joy != Vector2.zero)
            {
                // 交由 Rigidbody2D 移動，確保牆壁碰撞生效。
                movementVelocity = joy * 4f;
                animator.speed = Mathf.Clamp(joy.magnitude, 0.4f, 1f);
            }
            else if (GameInput.GetKey(KeyCode.W))
            {
                movementVelocity = Vector2.up * 4f;
            }
            else if (GameInput.GetKey(KeyCode.A))
            {
                movementVelocity = Vector2.left * 4f;
            }
            else if (GameInput.GetKey(KeyCode.S))
            {
                movementVelocity = Vector2.down * 4f;
            }
            else if (GameInput.GetKey(KeyCode.D))
            {
                movementVelocity = Vector2.right * 4f;
            }
            else
            {
                animator.speed = 0;
            }
        }
    }

    void FixedUpdate()
    {
        if (rigidbody2D == null || movementVelocity == Vector2.zero) return;
        rigidbody2D.MovePosition(rigidbody2D.position + movementVelocity * Time.fixedDeltaTime);
    }
}
