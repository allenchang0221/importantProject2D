using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>跨場景循環播放音樂，答題與解析共用同一段播放進度。</summary>
public sealed class BackgroundMusic : MonoBehaviour
{
    const float Volume = 0.45f;
    const float FadeSeconds = 0.5f;
    static BackgroundMusic instance;

    AudioSource general, quiz, current;
    bool quizScene, fading;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        var root = new GameObject("[BackgroundMusic]");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<BackgroundMusic>();
    }

    void Awake()
    {
        general = CreateTrack("Music/bgm");
        quiz = CreateTrack("Music/答題");
        SceneManager.activeSceneChanged += OnSceneChanged;
        OnSceneChanged(default, SceneManager.GetActiveScene());
    }

    AudioSource CreateTrack(string path)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.volume = 0f;
        source.clip = Resources.Load<AudioClip>(path);
        if (source.clip == null) Debug.LogError($"找不到背景音樂 Resources/{path}");
        return source;
    }

    void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        if (instance == this) instance = null;
    }

    void OnSceneChanged(Scene previous, Scene next)
    {
        quizScene = next.name == "question" || next.name == "showIsTrue";
    }

    void LateUpdate()
    {
        // 連機答題和紀錄詳情在主場景內切換面板，等當幀的介面更新完再選曲。
        bool answering = quizScene || LanBattleMode.IsBattleVisible || questionHistory.IsDetailVisible;
        AudioSource next = answering ? quiz : general;
        if (current != next)
        {
            if (next.clip == null) return;
            current = next;
            current.UnPause();
            if (!current.isPlaying) current.Play();
            fading = true;
        }

        if (!fading) return;
        AudioSource other = current == quiz ? general : quiz;
        float step = Volume * Time.unscaledDeltaTime / FadeSeconds;
        current.volume = Mathf.MoveTowards(current.volume, Volume, step);
        other.volume = Mathf.MoveTowards(other.volume, 0f, step);
        if (current.volume < Volume || other.volume > 0f) return;
        other.Pause();
        fading = false;
    }
}
