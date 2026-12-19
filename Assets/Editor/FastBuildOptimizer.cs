using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 兼顧「匯出速度」與「手機執行流暢度／穩定性」的建置設定工具：
/// - Android 一律維持 IL2CPP Release + OptimizeSize（避免 Debug IL2CPP 造成 libil2cpp.so 暴增到 80MB+、開機黑屏與嚴重卡頓）。
/// - Android Graphics API 維持 Automatic（Vulkan + OpenGLES3），不強制剔除內建 Shader 變體，避免黑屏。
/// - 提供固定快取路徑一鍵增量匯出 APK / WebGL，並保留 WebGL 的 PROJECT:BladeOfQuiz / Gzip 設定。
/// </summary>
[InitializeOnLoad]
public sealed class FastBuildOptimizer
{
    const string PrefReleaseMode = "FastBuildOptimizer.ReleaseMode";
    const string AndroidBuildDir = "Builds/Android";
    const string AndroidApkPath = "Builds/Android/studyGame.apk";
    const string WebGLBuildDir = "Builds/WebGL";

    static FastBuildOptimizer()
    {
        EditorApplication.delayCall += ApplySafeDefaults;
    }

    static void ApplySafeDefaults()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            return;

        // 確保不會殘留 ForceFastCompressor 或錯誤的 Debug IL2CPP 狀態
        if (EditorUserBuildSettings.overrideTextureCompression == OverrideTextureCompression.ForceFastCompressor)
            EditorUserBuildSettings.overrideTextureCompression = OverrideTextureCompression.NoOverride;
    }

    [MenuItem("Tools/快速匯出加速/套用建議匯出設定 (流暢穩定 + 加速)", false, 1)]
    public static void ApplyFastestSettings()
    {
        EditorPrefs.SetBool(PrefReleaseMode, false);

        // Android：IL2CPP ARM64 + OptimizeSize（縮小體積＋加速建置）+ Release（確保手機流暢不卡頓）
        // Graphics API 維持 Automatic（避免特定裝置強制 OpenGLES3 黑屏）
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Android, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Android, Il2CppCompilerConfiguration.Release);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, true);

        // WebGL：保留模板設定，使用 OptimizeSize + Release + BuildTimes 平衡速度與執行順暢
        PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.WebGL, Il2CppCompilerConfiguration.Release);
        if (PlayerSettings.WebGL.compressionFormat == WebGLCompressionFormat.Brotli)
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        SetWebGLCodeOptimization(4); // WasmCodeOptimization.BuildTimes

        EditorUserBuildSettings.overrideTextureCompression = OverrideTextureCompression.NoOverride;

        AssetDatabase.SaveAssets();
        Debug.Log("[FastBuildOptimizer] 已套用穩定加速設定：Android/WebGL IL2CPP Release + OptimizeSize、Android Automatic Graphics API、WebGL BuildTimes。");
    }

    [MenuItem("Tools/快速匯出加速/切換為正式發佈設定 (Release + Gzip)", false, 2)]
    public static void ApplyReleaseSettings()
    {
        EditorPrefs.SetBool(PrefReleaseMode, true);

        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Android, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Android, Il2CppCompilerConfiguration.Release);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, true);

        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.WebGL, Il2CppCompilerConfiguration.Release);
        SetWebGLCodeOptimization(2); // WasmCodeOptimization.DiskSize

        EditorUserBuildSettings.overrideTextureCompression = OverrideTextureCompression.NoOverride;

        AssetDatabase.SaveAssets();
        Debug.Log("[FastBuildOptimizer] 已切換為正式發佈設定：IL2CPP Release + OptimizeSize、Android Automatic Graphics API、WebGL Gzip + DiskSize。");
    }

    [MenuItem("Tools/快速匯出加速/一鍵匯出 Android APK (固定快取路徑)", false, 20)]
    public static void QuickBuildAndroidApk()
    {
        ApplyFastestSettings();
        Directory.CreateDirectory(AndroidBuildDir);
        EditorUserBuildSettings.buildAppBundle = false;

        string[] scenes = GetEnabledScenes();
        if (scenes.Length == 0)
        {
            Debug.LogError("[FastBuildOptimizer] Build Settings 中沒有啟用任何場景。");
            return;
        }

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = AndroidApkPath,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.CompressWithLz4
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        LogBuildResult("Android APK", report, AndroidApkPath);
    }

    [MenuItem("Tools/快速匯出加速/一鍵匯出 WebGL (固定快取路徑)", false, 21)]
    public static void QuickBuildWebGL()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
        {
            const string message = "目前的 Unity Editor 尚未載入 WebGL Build Support。請在 Unity Hub 為 Unity 2022.3.62f3 安裝 WebGL Build Support，完全關閉並重新開啟 Unity 後再匯出。";
            Debug.LogError("[FastBuildOptimizer] " + message);
            if (!Application.isBatchMode) EditorUtility.DisplayDialog("無法匯出 WebGL", message, "確定");
            return;
        }

        string[] scenes = GetEnabledScenes();
        if (scenes.Length == 0)
        {
            Debug.LogError("[FastBuildOptimizer] Build Settings 中沒有啟用任何場景。");
            return;
        }

        ApplyFastestSettings();
        string absoluteOutputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", WebGLBuildDir));
        Directory.CreateDirectory(absoluteOutputPath);

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = absoluteOutputPath,
            target = BuildTarget.WebGL,
            targetGroup = BuildTargetGroup.WebGL,
            options = BuildOptions.None
        };

        try
        {
            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("WebGL", report, absoluteOutputPath);
        }
        catch (Exception e)
        {
            string details = e.ToString();
            bool targetNotLoaded = details.IndexOf("Build target 'WebGL' not supported", StringComparison.OrdinalIgnoreCase) >= 0;
            string hint = targetNotLoaded
                ? "\n\n請先關閉並重新開啟 Unity，讓 WebGL Build Support 載入後再匯出。若仍失敗，請在 Unity Hub 的 Unity 2022.3.62f3 安裝項目選擇 Add Modules 修復 WebGL Build Support，再重新啟動 Unity。"
                : "";
            Debug.LogError("[FastBuildOptimizer] WebGL 匯出失敗：" + details);
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("WebGL 匯出失敗", e.Message + hint, "確定");
        }    }

    static string[] GetEnabledScenes()
    {
        return EditorBuildSettings.scenes
            .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
            .Select(s => s.path)
            .ToArray();
    }

    static void LogBuildResult(string label, BuildReport report, string outputPath)
    {
        if (report == null)
        {
            Debug.LogError("[FastBuildOptimizer] " + label + " 匯出失敗，Unity 沒有回傳建置報告。");
            return;
        }

        BuildSummary summary = report.summary;
        string absoluteOutputPath = Path.GetFullPath(outputPath);
        string reportOutputPath = string.IsNullOrWhiteSpace(summary.outputPath) ? "(Unity 未回報輸出路徑)" : summary.outputPath;

        if (summary.result == BuildResult.Succeeded)
        {
            if (label == "WebGL")
            {
                string buildDirectory = Path.Combine(absoluteOutputPath, "Build");
                string[] buildFiles = Directory.Exists(buildDirectory)
                    ? Directory.GetFiles(buildDirectory, "*", SearchOption.AllDirectories)
                    : Array.Empty<string>();
                bool hasIndex = File.Exists(Path.Combine(absoluteOutputPath, "index.html"));
                bool hasLoader = buildFiles.Any(file => file.IndexOf(".loader.js", StringComparison.OrdinalIgnoreCase) >= 0);
                bool hasWasm = buildFiles.Any(file => file.IndexOf(".wasm", StringComparison.OrdinalIgnoreCase) >= 0);
                bool hasData = buildFiles.Any(file => file.IndexOf(".data", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!hasIndex || !hasLoader || !hasWasm || !hasData)
                {
                    var missing = new System.Collections.Generic.List<string>();
                    if (!hasIndex) missing.Add("index.html");
                    if (!hasLoader) missing.Add("WebGL loader");
                    if (!hasWasm) missing.Add("WASM");
                    if (!hasData) missing.Add("data");

                    string hint;
                    try
                    {
                        hint = BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL)
                            ? "Unity 的建置模組未載入完成，請關閉並重新開啟 Unity 後再試。若仍失敗，請在 Unity Hub 的 Unity 2022.3.62f3 安裝項目選擇 Add Modules，修復 WebGL Build Support，再重新啟動 Unity。"
                            : "此 Unity Editor 尚未載入 WebGL Build Support。請在 Unity Hub 的 Unity 2022.3.62f3 安裝項目選擇 Add Modules 安裝該模組，然後重新啟動 Unity。";
                    }
                    catch
                    {
                        hint = "請在 Unity Hub 檢查並修復 WebGL Build Support，重新啟動 Unity 後再匯出。";
                    }

                    string message =
                        "WebGL 匯出未完成，缺少 " + string.Join("、", missing) + "。\n" +
                        "建置回報輸出路徑：" + reportOutputPath + "\n" +
                        "請查看 Console 的 WebGL Build target 錯誤。" + hint;
                    Debug.LogError(
                        "[FastBuildOptimizer] " + message +
                        "\n設定的輸出資料夾：" + absoluteOutputPath +
                        "\n建置結果：" + summary.result + "，回報大小：" + summary.totalSize + " bytes。");
                    if (!Application.isBatchMode) EditorUtility.DisplayDialog("WebGL 匯出未完成", message, "確定");
                    return;
                }
            }

            Debug.Log(
                "[FastBuildOptimizer] " + label + " 匯出成功！耗時 " + summary.totalTime.TotalSeconds.ToString("F1") +
                " 秒，輸出：" + absoluteOutputPath +
                (label == "WebGL" ? "，檔案大小：" + summary.totalSize + " bytes" : ""));
            if (!Application.isBatchMode) EditorUtility.RevealInFinder(absoluteOutputPath);
        }
        else
        {
            Debug.LogError(
                "[FastBuildOptimizer] " + label + " 匯出失敗（" + summary.result +
                "），耗時 " + summary.totalTime.TotalSeconds.ToString("F1") + " 秒。" +
                "\nUnity 回報輸出路徑：" + reportOutputPath +
                "\n建置檔案大小：" + summary.totalSize + " bytes");
        }
    }    static void SetWebGLCodeOptimization(int enumValue)
    {
        try
        {
            Type userBuildSettings = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
            if (userBuildSettings == null) return;
            PropertyInfo prop = userBuildSettings.GetProperty("codeOptimization", BindingFlags.Public | BindingFlags.Static);
            if (prop == null || !prop.CanWrite) return;
            object value = Enum.ToObject(prop.PropertyType, enumValue);
            prop.SetValue(null, value);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[FastBuildOptimizer] 設定 WebGL CodeOptimization 失敗：" + e.Message);
        }
    }
}
