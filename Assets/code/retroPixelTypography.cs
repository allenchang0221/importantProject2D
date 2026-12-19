using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>
/// Applies the bundled Traditional Chinese pixel font to scene and runtime UI text.
/// </summary>
public sealed class retroPixelTypography : MonoBehaviour
{
    const string PixelFontResourcePath = "Fonts/FusionPixel12pxProportionalzhTW";

    static retroPixelTypography instance;
    static Font pixelFont;
    static TMP_FontAsset pixelTMPFont;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;

        var go = new GameObject("[RetroPixelTypography]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<retroPixelTypography>();
    }

    /// <summary>Returns the bundled CJK pixel font for legacy Unity UI Text.</summary>
    public static Font LoadFont()
    {
        if (pixelFont == null)
            pixelFont = Resources.Load<Font>(PixelFontResourcePath);

        if (pixelFont != null) return pixelFont;

        return Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial" }, 32);
    }

    Coroutine sceneRefreshCoroutine;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += OnSceneLoaded;
        BuildTMPFont();
        ApplyToLoadedUI();
        ScheduleSceneRefresh();
    }

    void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyToLoadedUI();
        ScheduleSceneRefresh();
    }

    /// <summary>Returns the bundled CJK pixel font asset for TextMeshPro UI text.</summary>
    public static TMP_FontAsset LoadTMPFont()
    {
        if (pixelTMPFont == null)
        {
            Font source = LoadFont();
            if (source != null)
            {
                pixelTMPFont = TMP_FontAsset.CreateFontAsset(
                    source, 48, 4, GlyphRenderMode.SDFAA, 1024, 1024,
                    AtlasPopulationMode.Dynamic, true);
                if (pixelTMPFont != null)
                    pixelTMPFont.name = "Fusion Pixel 12px Proportional zh-TW (Runtime)";
            }
        }
        return pixelTMPFont;
    }

    void BuildTMPFont()
    {
        LoadTMPFont();
    }

    void ScheduleSceneRefresh()
    {
        if (sceneRefreshCoroutine != null) StopCoroutine(sceneRefreshCoroutine);
        sceneRefreshCoroutine = StartCoroutine(RefreshAfterSceneLoad());
    }

    IEnumerator RefreshAfterSceneLoad()
    {
        // 只在場景載入後補掃幾次以涵蓋 AfterSceneLoad 建立的 UI，避免每 0.35 秒全場 FindObjectsOfType 造成手機卡頓
        yield return null;
        ApplyToLoadedUI();
        yield return new WaitForSecondsRealtime(0.5f);
        ApplyToLoadedUI();
        sceneRefreshCoroutine = null;
    }

    void ApplyToLoadedUI()
    {
        Font source = LoadFont();
        if (source == null) return;

        foreach (Text text in FindObjectsOfType<Text>(true))
        {
            if (text.font != source) text.font = source;
        }

        if (pixelTMPFont == null) BuildTMPFont();
        if (pixelTMPFont != null)
        {
            foreach (TMP_Text text in FindObjectsOfType<TMP_Text>(true))
                if (text.font != pixelTMPFont) text.font = pixelTMPFont;
        }

        foreach (Canvas canvas in FindObjectsOfType<Canvas>(true))
            canvas.pixelPerfect = false;
    }
}
