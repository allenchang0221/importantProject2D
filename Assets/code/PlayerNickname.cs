using System;
using System.Globalization;
using UnityEngine;

public static class PlayerNickname
{
    // 沿用區網對戰的存檔鍵，讓舊玩家直接帶入原本的暱稱。
    const string Key = "lan_battle_nickname";
    public const string AccountCreatedSaveKey = "game_account_created_utc_ticks";
    public const int MaxLength = 12;
    public const int RenameCost = 500;
    public static string Current
    {
        get
        {
            string current = Normalize(PlayerPrefs.GetString(Key, ""));
            if (!string.IsNullOrEmpty(current)) EnsureAccountCreatedUtcTicks();
            return current;
        }
    }
    public static long AccountCreatedUtcTicks => EnsureAccountCreatedUtcTicks();
    public static event Action<string> Changed;

    static long EnsureAccountCreatedUtcTicks()
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        string saved = PlayerPrefs.GetString(AccountCreatedSaveKey, "");
        if (long.TryParse(saved, NumberStyles.Integer, CultureInfo.InvariantCulture, out long existing) &&
            existing > 0 && existing <= nowTicks)
            return existing;

        long firstRecordTicks = questionHistory.GetEarliestRecordUtcTicks(
            PlayerPrefs.GetString("question_history", ""));
        long createdTicks = firstRecordTicks > 0 && firstRecordTicks <= nowTicks ? firstRecordTicks : nowTicks;
        PlayerPrefs.SetString(AccountCreatedSaveKey, createdTicks.ToString(CultureInfo.InvariantCulture));
        PlayerPrefs.Save();
        return createdTicks;
    }

    public static void RestoreAccountCreatedUtcTicks(long utcTicks, string legacyHistory)
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        if (utcTicks <= 0 || utcTicks > nowTicks)
            utcTicks = questionHistory.GetEarliestRecordUtcTicks(legacyHistory);
        if (utcTicks <= 0 || utcTicks > nowTicks) utcTicks = nowTicks;
        PlayerPrefs.SetString(AccountCreatedSaveKey, utcTicks.ToString(CultureInfo.InvariantCulture));
    }

    public enum RenameStatus
    {
        Success,
        Unchanged,
        Empty,
        InsufficientCoins
    }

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
        EnsureAccountCreatedUtcTicks();
        PlayerPrefs.Save();
        Changed?.Invoke(name);
        GoogleAccountManager.NotifyLocalDataChanged();
        return true;
    }

    public static RenameStatus TryRename(string value, out string name, out bool charged)
    {
        charged = false;
        name = Normalize(value);
        if (name.Length == 0) return RenameStatus.Empty;

        string current = Current;
        if (name == current) return RenameStatus.Unchanged;

        bool needsFee = !string.IsNullOrEmpty(current);
        if (needsFee && !InfinitePracticeMode.TrySpendCoins(RenameCost))
            return RenameStatus.InsufficientCoins;

        charged = needsFee;
        PlayerPrefs.SetString(Key, name);
        PlayerPrefs.Save();
        Changed?.Invoke(name);
        GoogleAccountManager.NotifyLocalDataChanged();
        return RenameStatus.Success;
    }

    public static void Clear()
    {
        bool changed = PlayerPrefs.HasKey(Key) || PlayerPrefs.HasKey(AccountCreatedSaveKey);
        if (!changed) return;
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.DeleteKey(AccountCreatedSaveKey);
        PlayerPrefs.Save();
        Changed?.Invoke("");
    }

    public static void NotifyCleared()
    {
        Changed?.Invoke("");
    }
}
