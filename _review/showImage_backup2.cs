using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class showImage : MonoBehaviour
{
    public RawImage myRawImage;
    public TextMeshProUGUI showYourAns;
    Texture2D texture;
    public static char correct = 'A';
    public static char ans = 'Z';
    public static string currentQuestionName; // 結果畫面用來載入同一張題目圖給 Gemini

    [Header("介面")]
    public TextMeshProUGUI questionInfo;
    public Button[] optionButtons;
    public Button submitButton;
    [Tooltip("題目圖最多放大幾倍（太大會糊）")]
    public float maxImageUpscale = 1.6f;
    public Color optionNormal = new Color32(30, 41, 59, 255);
    public Color optionSelected = new Color32(99, 102, 241, 255);
    public Color optionTextNormal = new Color32(203, 213, 225, 255);
    public Color optionTextSelected = Color.white;

    [Header("點題目放大（和 showIsTrue 一樣）")]
    public Button questionZoomButton;   // 點題目卡片可以放大
    public GameObject zoomOverlay;
    public RawImage zoomImage;

    void Start()
    {
        ans = 'Z'; // 每題重新開始，避免沿用上一題的答案
        //List<Texture2D> files = Resources.LoadAll<Texture2D>("electronic").ToList();
        //string allFileName = string.Join("{", files.Select(f => f.name));
        //File.WriteAllText(Path.Combine(Application.dataPath, "Resources/electronic.txt"), allFileName);
        List<string> allFilesName = File.ReadAllText(Path.Combine(Application.dataPath, "Resources/electronic.txt")).Split("{", System.StringSplitOptions.RemoveEmptyEntries).ToList();
        // 載入 Resources/electronic 資料夾裡隨機一張題目圖
        texture = Resources.Load<Texture2D>($"electronic/{allFilesName[Random.Range(0, allFilesName.Count)]}");

        if (texture != null)
        {
            myRawImage.texture = texture;
            UIFit.FitRawImage(myRawImage, texture, maxImageUpscale);
            correct = texture.name.Last();
        }
        currentQuestionName = texture != null ? texture.name : null;

        if (questionInfo != null)
            questionInfo.text = DescribeQuestion(currentQuestionName);

        // 點題目卡片放大，點任何地方關閉
        if (zoomImage != null) zoomImage.texture = texture;
        if (questionZoomButton != null) questionZoomButton.onClick.AddListener(() => SetZoom(true));
        if (zoomOverlay != null)
        {
            Button close = zoomOverlay.GetComponent<Button>();
            if (close != null) close.onClick.AddListener(() => SetZoom(false));
            zoomOverlay.SetActive(false);
        }

        RefreshSelection();
    }

    void Update()
    {
        // 放大中：Esc / Enter / 空白鍵關掉放大畫面
        if (zoomOverlay != null && zoomOverlay.activeSelf &&
            (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space)))
            SetZoom(false);
    }

    public void SetZoom(bool on)
    {
        if (zoomOverlay == null) return;
        zoomOverlay.SetActive(on);
        if (on && zoomImage != null && zoomImage.texture != null)
        {
            Canvas.ForceUpdateCanvases();
            UIFit.FitRawImage(zoomImage, zoomImage.texture, 2.2f);
        }
    }

    public void chooseAnswer(GameObject gameObject)
    {
        ans = gameObject.name[0];
        RefreshSelection();
    }

    public void submit()
    {
        SceneManager.LoadScene("showIsTrue");
    }

    void RefreshSelection()
    {
        if (showYourAns != null)
            showYourAns.text = ans == 'Z' ? "請選擇一個答案" : "你的答案：<b>" + ans + "</b>";

        if (optionButtons != null)
        {
            foreach (Button b in optionButtons)
            {
                if (b == null) continue;
                bool selected = b.name.Length > 0 && b.name[0] == ans;
                if (b.image != null) b.image.color = selected ? optionSelected : optionNormal;
                foreach (TMP_Text t in b.GetComponentsInChildren<TMP_Text>())
                    t.color = selected ? optionTextSelected : optionTextNormal;
            }
        }

        if (submitButton != null)
            submitButton.interactable = ans != 'Z';
    }

    /// <summary>從檔名（例如「易_ch6+實習+1+A」「中_ch1_07_B」）整理出難度與章節。</summary>
    public static string DescribeQuestion(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        string diff = "", color = "#94A3B8";
        switch (name[0])
        {
            case '易': diff = "簡單"; color = "#34D399"; break;
            case '中': diff = "中等"; color = "#FBBF24"; break;
            case '難': diff = "困難"; color = "#F87171"; break;
        }

        var parts = new List<string>();
        Match m = Regex.Match(name, @"ch(\d+)");
        if (m.Success) parts.Add("第 " + int.Parse(m.Groups[1].Value) + " 章");
        string[] tokens = name.Split('+', '_');   // 例如 [易, ch6, 實習, 1, A] 或 [中, ch2, 歷屆, 02, B]
        if (tokens.Length >= 4 && !Regex.IsMatch(tokens[2], @"^\d+$")) parts.Add(tokens[2]);

        string s = diff.Length > 0 ? "<color=" + color + ">● " + diff + "</color>" : "";
        if (parts.Count > 0) s += (s.Length > 0 ? "　　" : "") + string.Join(" · ", parts);
        return s;
    }
}
