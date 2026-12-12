using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>開啟各平台原生檔案選擇器，選取 HTML 題庫後回呼 homeSubjectSelector。</summary>
public static class CustomQuestionFilePicker
{
    public static void Open(string receiver)
    {
#if UNITY_EDITOR
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        string path = EditorUtility.OpenFilePanel("選擇個人題庫 HTML", Directory.Exists(downloads) ? downloads : Application.dataPath, "html");
        SendPath(receiver, path);
#elif UNITY_STANDALONE_WIN
        SendPath(receiver, PickWindows());
#elif UNITY_STANDALONE_OSX
        PickWithProcess(receiver, "osascript", "-e \"POSIX path of (choose file of type {\\\"public.html\\\"} with prompt \\\"選擇題庫 HTML\\\")\"");
#elif UNITY_STANDALONE_LINUX
        PickLinux(receiver);
#elif UNITY_ANDROID
        try
        {
            using (var picker = new AndroidJavaClass("com.importantproject2d.filepicker.QuestionFilePicker"))
                picker.CallStatic("pick", receiver, "OnQuestionHtmlSelected", "OnQuestionPickerError");
        }
        catch (Exception e) { SendError(receiver, e.Message); }
#elif UNITY_IOS
        QuestionFilePickerOpen(receiver, "OnQuestionHtmlSelected", "OnQuestionPickerError");
#elif UNITY_WEBGL
        QuestionFilePickerOpen(receiver, "OnQuestionHtmlContentSelected", "OnQuestionPickerError");
#else
        SendError(receiver, "這個平台目前沒有可用的 HTML 檔案選擇器。");
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenFileName
    {
        public int size;
        public IntPtr owner;
        public IntPtr instance;
        public IntPtr filter;
        public IntPtr customFilter;
        public int maxCustomFilter;
        public int filterIndex;
        public IntPtr file;
        public int maxFile;
        public IntPtr fileTitle;
        public int maxFileTitle;
        public IntPtr initialDirectory;
        public IntPtr title;
        public int flags;
        public short fileOffset;
        public short fileExtension;
        public IntPtr defaultExtension;
        public IntPtr customData;
        public IntPtr hook;
        public IntPtr templateName;
        public IntPtr reserved;
        public int reserved2;
        public int flagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetOpenFileName(ref OpenFileName fileName);

    static string PickWindows()
    {
        IntPtr buffer = Marshal.AllocHGlobal(32768);
        IntPtr filter = Marshal.StringToHGlobalUni("HTML 題庫 (*.html;*.htm)\0*.html;*.htm\0所有檔案 (*.*)\0*.*\0\0");
        IntPtr initial = Marshal.StringToHGlobalUni(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        IntPtr titlePtr = Marshal.StringToHGlobalUni("選擇個人題庫 HTML");
        try
        {
            for (int i = 0; i < 16384; i++) Marshal.WriteInt16(buffer, i * 2, 0);
            var ofn = new OpenFileName
            {
                size = Marshal.SizeOf(typeof(OpenFileName)),
                filter = filter,
                filterIndex = 1,
                file = buffer,
                maxFile = 16384,
                initialDirectory = initial,
                title = titlePtr,
                flags = 0x00001000 | 0x00000800 | 0x00000008
            };
            return GetOpenFileName(ref ofn) ? Marshal.PtrToStringUni(buffer) : "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(filter);
            Marshal.FreeHGlobal(initial);
            Marshal.FreeHGlobal(titlePtr);
        }
    }
#endif

#if (UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX) && !UNITY_EDITOR
    static string RunPickerProcess(string executable, string arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(executable, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using (var process = System.Diagnostics.Process.Start(start))
        {
            string path = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return path;
        }
    }

    static void PickWithProcess(string receiver, string executable, string arguments)
    {
        try { SendPath(receiver, RunPickerProcess(executable, arguments)); }
        catch (Exception e) { SendError(receiver, e.Message); }
    }
#endif

#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
    static void PickLinux(string receiver)
    {
        try { SendPath(receiver, RunPickerProcess("zenity", "--file-selection --title=\"選擇個人題庫 HTML\" --file-filter=\"HTML | *.html *.htm\"")); }
        catch
        {
            try { SendPath(receiver, RunPickerProcess("kdialog", "--getopenfilename . \"HTML 題庫 (*.html *.htm)\"")); }
            catch (Exception e) { SendError(receiver, "找不到系統檔案選擇器（zenity 或 kdialog）。" + e.Message); }
        }
    }
#endif

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void QuestionFilePickerOpen(string receiver, string pathCallback, string errorCallback);
#elif UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void QuestionFilePickerOpen(string receiver, string contentCallback, string errorCallback);
#endif

    static void SendPath(string receiver, string path)
    {
        GameObject target = GameObject.Find(receiver);
        if (target != null) target.SendMessage("OnQuestionHtmlSelected", path ?? "", SendMessageOptions.DontRequireReceiver);
    }

    static void SendError(string receiver, string message)
    {
        GameObject target = GameObject.Find(receiver);
        if (target != null) target.SendMessage("OnQuestionPickerError", message ?? "檔案選取失敗。", SendMessageOptions.DontRequireReceiver);
    }
}
