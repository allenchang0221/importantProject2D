using System;
using UnityEngine;

public static class PlayerNickname
{
    // 沿用區網對戰的存檔鍵，讓舊玩家直接帶入原本的暱稱。
    const string Key = "lan_battle_nickname";
    public const int MaxLength = 12;
    public static string Current => Normalize(PlayerPrefs.GetString(Key, ""));
    public static event Action<string> Changed;

    public static string Normalize(string value)
    {
        // 區網訊息以 | 和換行分隔。
        string name = (value ?? "").Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (name.Length > MaxLength) name = name.Substring(0, MaxLength);
        if (name.Length > 0 && char.IsHighSurrogate(name[name.Length - 1]))
            name = name.Substring(0, name.Length - 1);
        return name.TrimEnd();
    }

    public static bool TrySave(string value, out string name)
    {
        name = Normalize(value);
        if (name.Length == 0) return false;
        if (name == Current) return true;
        PlayerPrefs.SetString(Key, name);
        PlayerPrefs.Save();
        Changed?.Invoke(name);
        return true;
    }
}
