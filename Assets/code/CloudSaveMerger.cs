using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

/// <summary>
/// 多裝置無衝突三方合併器（Base / Local / Cloud）。
/// - 累計型集合（圖鑑、做題紀錄、自訂題庫）採聯集去重合併。
/// - 可重複收集清單（背包怪獸）採三方增量合併，兩台裝置同時捕獲同種怪獸也不會遺失。
/// - 可加減數值（金幣）採三方差額合併（PN-Counter 語意），同時賺取與花費皆準確結算。
/// - 單調累計計數（總答對數、總作答數）採三方增量合併且不低於做題紀錄實計數。
/// - 覆寫型設定（暱稱、跟隨寵物、科目篩選）採三方變更偵測 + 欄位級時間戳 LWW（Last-Writer-Wins）。
/// </summary>
public static class CloudSaveMerger
{
    const int MaxHistoryRecords = 500;
    const int DefaultStartingCoins = 1000;

    [Serializable]
    sealed class CustomQuestionWrapper
    {
        public QuestionBank.Question[] questions;
    }

    sealed class HistoryEntry
    {
        public string rawLine;
        public string dedupeKey;
        public long ticks;
    }

    public static GoogleAccountManager.CloudSaveEnvelope CloneEnvelope(GoogleAccountManager.CloudSaveEnvelope src)
    {
        if (src == null) return null;
        var clone = new GoogleAccountManager.CloudSaveEnvelope
        {
            schemaVersion = src.schemaVersion,
            googleSub = src.googleSub,
            revision = src.revision,
            lastWriterDeviceId = src.lastWriterDeviceId,
            writeToken = src.writeToken,
            updatedUtcTicks = src.updatedUtcTicks,
            updatedIso = src.updatedIso,
            fieldTimestamps = src.fieldTimestamps != null
                ? new GoogleAccountManager.FieldTimestamps
                {
                    nicknameTicks = src.fieldTimestamps.nicknameTicks,
                    petTicks = src.fieldTimestamps.petTicks,
                    subjectTicks = src.fieldTimestamps.subjectTicks
                }
                : null,
            data = src.data != null ? CloneData(src.data) : null
        };
        return clone;
    }

    public static saveCode.SaveData CloneData(saveCode.SaveData src)
    {
        if (src == null) return null;
        return new saveCode.SaveData
        {
            version = src.version,
            created = src.created,
            nickname = src.nickname,
            dex = src.dex,
            history = src.history,
            backpack = src.backpack,
            pet = src.pet,
            coins = src.coins,
            totalCorrect = src.totalCorrect,
            totalAnswered = src.totalAnswered,
            accountCreatedUtcTicks = src.accountCreatedUtcTicks,
            customQuestions = src.customQuestions,
            subjectSelection = src.subjectSelection,
            legacySubjectSelection = src.legacySubjectSelection
        };
    }

    public static bool AreDataEquivalent(saveCode.SaveData a, saveCode.SaveData b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        return string.Equals(a.nickname ?? "", b.nickname ?? "", StringComparison.Ordinal) &&
               string.Equals(a.dex ?? "", b.dex ?? "", StringComparison.Ordinal) &&
               string.Equals(a.history ?? "", b.history ?? "", StringComparison.Ordinal) &&
               string.Equals(a.backpack ?? "", b.backpack ?? "", StringComparison.Ordinal) &&
               string.Equals(a.pet ?? "", b.pet ?? "", StringComparison.Ordinal) &&
               a.coins == b.coins &&
               a.totalCorrect == b.totalCorrect &&
               a.totalAnswered == b.totalAnswered &&
               a.accountCreatedUtcTicks == b.accountCreatedUtcTicks &&
               string.Equals(a.customQuestions ?? "", b.customQuestions ?? "", StringComparison.Ordinal) &&
               string.Equals(NormalizeSubject(a.subjectSelection), NormalizeSubject(b.subjectSelection), StringComparison.Ordinal) &&
               string.Equals(NormalizeSubject(a.legacySubjectSelection ?? a.subjectSelection),
                   NormalizeSubject(b.legacySubjectSelection ?? b.subjectSelection), StringComparison.Ordinal);
    }

    /// <summary>
    /// 執行三方無衝突合併。
    /// 若 local 沒有相對於 base 的本機修改（localHasPendingChanges == false），則以 cloud 為主避免還原已刪除或舊資料。
    /// </summary>
    public static GoogleAccountManager.CloudSaveEnvelope Merge(
        GoogleAccountManager.CloudSaveEnvelope baseEnv,
        GoogleAccountManager.CloudSaveEnvelope localEnv,
        GoogleAccountManager.CloudSaveEnvelope cloudEnv,
        bool localHasPendingChanges,
        string localDeviceId)
    {
        bool hasLocal = localEnv != null && localEnv.data != null;
        bool hasCloud = cloudEnv != null && cloudEnv.data != null;

        if (!hasLocal && !hasCloud) return null;
        if (!hasCloud)
        {
            GoogleAccountManager.CloudSaveEnvelope onlyLocal = CloneEnvelope(localEnv);
            EnsureEnvelopeMetadata(onlyLocal, localDeviceId, 0);
            return onlyLocal;
        }
        if (!hasLocal)
        {
            GoogleAccountManager.CloudSaveEnvelope onlyCloud = CloneEnvelope(cloudEnv);
            EnsureEnvelopeMetadata(onlyCloud, cloudEnv.lastWriterDeviceId, cloudEnv.revision);
            return onlyCloud;
        }

        // 若本機沒有待上傳修改，且雲端版本不同於本機，直接採納雲端最新狀態，不覆寫雲端設定。
        if (!localHasPendingChanges)
        {
            GoogleAccountManager.CloudSaveEnvelope adopted = CloneEnvelope(cloudEnv);
            EnsureEnvelopeMetadata(adopted, cloudEnv.lastWriterDeviceId, cloudEnv.revision);
            return adopted;
        }

        saveCode.SaveData baseData = baseEnv != null ? baseEnv.data : null;
        saveCode.SaveData localData = localEnv.data;
        saveCode.SaveData cloudData = cloudEnv.data;

        bool hasBase = baseData != null;

        // 1. 背包（可重複怪獸清單，三方增量合併）
        string mergedBackpack = MergeBackpack(
            hasBase ? baseData.backpack : null,
            localData.backpack,
            cloudData.backpack,
            hasBase);

        // 2. 圖鑑（怪獸集合聯集，並自動補齊背包中所有怪獸）
        string mergedDex = MergeDex(cloudData.dex, localData.dex, mergedBackpack);

        // 3. 做題紀錄（聯集去重、依時間由新到舊排序、保留最近 500 筆）
        string mergedHistory = MergeHistory(cloudData.history, localData.history);
        questionHistory.CountFromHistoryString(mergedHistory, out int historyCorrect, out int historyAnswered);

        // 4. 累計答對 / 累計作答（三方單調增量）
        int mergedCorrect = MergeMonotonicCounter(
            hasBase ? Mathf.Max(0, baseData.totalCorrect) : 0,
            Mathf.Max(0, localData.totalCorrect),
            Mathf.Max(0, cloudData.totalCorrect),
            hasBase,
            historyCorrect);

        int mergedAnswered = MergeMonotonicCounter(
            hasBase ? Mathf.Max(0, baseData.totalAnswered) : 0,
            Mathf.Max(0, localData.totalAnswered),
            Mathf.Max(0, cloudData.totalAnswered),
            hasBase,
            Mathf.Max(historyAnswered, mergedCorrect));

        // 5. 金幣（三方差額合併：cloud + (local - base)，下限 0）
        int mergedCoins = MergeCoins(
            hasBase ? Mathf.Max(0, baseData.coins) : DefaultStartingCoins,
            Mathf.Max(0, localData.coins),
            Mathf.Max(0, cloudData.coins),
            hasBase,
            localEnv.updatedUtcTicks,
            cloudEnv.updatedUtcTicks);

        // 6. 自訂題庫（依題目 ID 聯集合併；相同 ID 取較新或本機剛匯入者）
        string mergedCustomQuestions = MergeCustomQuestions(
            hasBase ? baseData.customQuestions : null,
            localData.customQuestions,
            cloudData.customQuestions,
            localEnv.updatedUtcTicks >= cloudEnv.updatedUtcTicks);

        // 7. 暱稱（三方 + 欄位時間戳 LWW，不以空白覆蓋非空暱稱）
        string mergedNickname = MergeScalarLww(
            hasBase ? (baseData.nickname ?? "") : null,
            localData.nickname ?? "",
            cloudData.nickname ?? "",
            GetNicknameTicks(localEnv),
            GetNicknameTicks(cloudEnv),
            localDeviceId,
            cloudEnv.lastWriterDeviceId,
            preferNonEmpty: true,
            out long mergedNicknameTicks);

        // 8. 跟隨寵物（三方 + 欄位時間戳 LWW）
        string mergedPet = MergeScalarLww(
            hasBase ? (baseData.pet ?? "") : null,
            localData.pet ?? "",
            cloudData.pet ?? "",
            GetPetTicks(localEnv),
            GetPetTicks(cloudEnv),
            localDeviceId,
            cloudEnv.lastWriterDeviceId,
            preferNonEmpty: false,
            out long mergedPetTicks);

        // 9. 科目篩選（三方 + 欄位時間戳 LWW）
        string localSubj = NormalizeSubject(localData.subjectSelection);
        string cloudSubj = NormalizeSubject(cloudData.subjectSelection);
        string baseSubj = hasBase ? NormalizeSubject(baseData.subjectSelection) : null;
        string mergedSubj = MergeScalarLww(
            baseSubj,
            localSubj,
            cloudSubj,
            GetSubjectTicks(localEnv),
            GetSubjectTicks(cloudEnv),
            localDeviceId,
            cloudEnv.lastWriterDeviceId,
            preferNonEmpty: true,
            out long mergedSubjectTicks);

        string mergedLegacySubj = string.Equals(mergedSubj, localSubj, StringComparison.Ordinal)
            ? NormalizeSubject(localData.legacySubjectSelection ?? localSubj)
            : NormalizeSubject(cloudData.legacySubjectSelection ?? cloudSubj);

        long nowTicks = Math.Max(DateTime.UtcNow.Ticks,
            Math.Max(localEnv.updatedUtcTicks, cloudEnv.updatedUtcTicks) + 1);
        long nextRevision = Math.Max(localEnv.revision, cloudEnv.revision) + 1;
        long accountCreatedUtcTicks = EarliestPositive(
            hasBase ? baseData.accountCreatedUtcTicks : 0,
            localData.accountCreatedUtcTicks,
            cloudData.accountCreatedUtcTicks);
        if (accountCreatedUtcTicks <= 0)
            accountCreatedUtcTicks = questionHistory.GetEarliestRecordUtcTicks(mergedHistory);
        if (accountCreatedUtcTicks <= 0) accountCreatedUtcTicks = DateTime.UtcNow.Ticks;

        var mergedData = new saveCode.SaveData
        {
            version = Math.Max(5, Math.Max(localData.version, cloudData.version)),
            created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            nickname = mergedNickname,
            dex = mergedDex,
            history = mergedHistory,
            backpack = mergedBackpack,
            pet = mergedPet,
            coins = mergedCoins,
            totalCorrect = mergedCorrect,
            totalAnswered = mergedAnswered,
            accountCreatedUtcTicks = accountCreatedUtcTicks,
            customQuestions = mergedCustomQuestions,
            subjectSelection = mergedSubj,
            legacySubjectSelection = mergedLegacySubj
        };

        return new GoogleAccountManager.CloudSaveEnvelope
        {
            schemaVersion = 2,
            googleSub = !string.IsNullOrWhiteSpace(localEnv.googleSub) ? localEnv.googleSub : cloudEnv.googleSub,
            revision = nextRevision,
            lastWriterDeviceId = localDeviceId ?? "",
            writeToken = Guid.NewGuid().ToString("N"),
            updatedUtcTicks = nowTicks,
            updatedIso = new DateTime(nowTicks, DateTimeKind.Utc).ToString("o"),
            fieldTimestamps = new GoogleAccountManager.FieldTimestamps
            {
                nicknameTicks = mergedNicknameTicks,
                petTicks = mergedPetTicks,
                subjectTicks = mergedSubjectTicks
            },
            data = mergedData
        };
    }

    static long EarliestPositive(params long[] values)
    {
        long nowTicks = DateTime.UtcNow.Ticks;
        long earliest = long.MaxValue;
        foreach (long value in values)
            if (value > 0 && value <= nowTicks && value < earliest) earliest = value;
        return earliest == long.MaxValue ? 0 : earliest;
    }

    static void EnsureEnvelopeMetadata(GoogleAccountManager.CloudSaveEnvelope env, string deviceId, long minRevision)
    {
        if (env == null) return;
        env.schemaVersion = Math.Max(2, env.schemaVersion);
        if (env.revision < minRevision) env.revision = minRevision;
        if (string.IsNullOrWhiteSpace(env.lastWriterDeviceId)) env.lastWriterDeviceId = deviceId ?? "";
        if (env.updatedUtcTicks <= 0) env.updatedUtcTicks = DateTime.UtcNow.Ticks;
        if (string.IsNullOrWhiteSpace(env.updatedIso))
            env.updatedIso = new DateTime(env.updatedUtcTicks, DateTimeKind.Utc).ToString("o");
        if (env.fieldTimestamps == null)
        {
            env.fieldTimestamps = new GoogleAccountManager.FieldTimestamps
            {
                nicknameTicks = env.updatedUtcTicks,
                petTicks = env.updatedUtcTicks,
                subjectTicks = env.updatedUtcTicks
            };
        }
    }

    static string MergeDex(string cloudDex, string localDex, string mergedBackpack)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        AddPipeTokens(cloudDex, seen, ordered);
        AddPipeTokens(localDex, seen, ordered);
        AddPipeTokens(mergedBackpack, seen, ordered);
        return string.Join("|", ordered);
    }

    static void AddPipeTokens(string raw, HashSet<string> seen, List<string> ordered)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        string[] parts = raw.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i].Trim();
            if (token.Length > 0 && seen.Add(token))
                ordered.Add(token);
        }
    }

    static string MergeBackpack(string baseRaw, string localRaw, string cloudRaw, bool hasBase)
    {
        List<string> cloudList = SplitPipeList(cloudRaw);
        List<string> localList = SplitPipeList(localRaw);

        if (cloudList.Count == 0) return string.Join("|", localList);
        if (localList.Count == 0) return string.Join("|", cloudList);

        if (!hasBase)
        {
            // 無共同基準時，取每種怪獸數量的最大值，避免把兩邊原有怪獸重複疊加。
            Dictionary<string, int> cloudCounts = CountItems(cloudList);
            Dictionary<string, int> localCounts = CountItems(localList);
            var merged = new List<string>(cloudList);
            foreach (KeyValuePair<string, int> kv in localCounts)
            {
                cloudCounts.TryGetValue(kv.Key, out int cCount);
                int extra = kv.Value - cCount;
                for (int i = 0; i < extra; i++) merged.Add(kv.Key);
            }
            return string.Join("|", merged);
        }

        List<string> baseList = SplitPipeList(baseRaw);
        Dictionary<string, int> baseCounts = CountItems(baseList);
        Dictionary<string, int> localCountsWithBase = CountItems(localList);

        // 保留雲端完整清單，再補上本機相對於 base 新捕獲的怪獸。
        var result = new List<string>(cloudList);
        var localAddedRemaining = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, int> kv in localCountsWithBase)
        {
            baseCounts.TryGetValue(kv.Key, out int bCount);
            int added = kv.Value - bCount;
            if (added > 0) localAddedRemaining[kv.Key] = added;
        }

        // 依照 local 尾端順序擷取新增的怪獸，再維持原本捕獲順序附加。
        var appended = new List<string>();
        for (int i = localList.Count - 1; i >= 0 && localAddedRemaining.Count > 0; i--)
        {
            string item = localList[i];
            if (!localAddedRemaining.TryGetValue(item, out int rem) || rem <= 0) continue;
            appended.Add(item);
            if (rem == 1) localAddedRemaining.Remove(item);
            else localAddedRemaining[item] = rem - 1;
        }
        for (int i = appended.Count - 1; i >= 0; i--)
            result.Add(appended[i]);

        return string.Join("|", result);
    }

    static List<string> SplitPipeList(string raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        string[] parts = raw.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string item = parts[i].Trim();
            if (item.Length > 0) list.Add(item);
        }
        return list;
    }

    static Dictionary<string, int> CountItems(List<string> list)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
        {
            string item = list[i];
            counts.TryGetValue(item, out int cur);
            counts[item] = cur + 1;
        }
        return counts;
    }

    static string MergeHistory(string cloudHistory, string localHistory)
    {
        var byKey = new Dictionary<string, HistoryEntry>(StringComparer.Ordinal);
        AddHistoryLines(cloudHistory, byKey);
        AddHistoryLines(localHistory, byKey);
        if (byKey.Count == 0) return "";

        return string.Join("\n", byKey.Values
            .OrderByDescending(e => e.ticks)
            .ThenBy(e => e.dedupeKey, StringComparer.Ordinal)
            .Take(MaxHistoryRecords)
            .Select(e => e.rawLine));
    }

    static void AddHistoryLines(string raw, Dictionary<string, HistoryEntry> byKey)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        string[] lines = raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            string[] f = line.Split('\t');
            if (f.Length < 4 || f[1].Length == 0 || f[2].Length == 0) continue;
            long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks);
            string key = f[0] + "\t" + f[1] + "\t" + f[2] + "\t" + f[3];
            if (!byKey.TryGetValue(key, out HistoryEntry existing) || line.Length > existing.rawLine.Length)
            {
                byKey[key] = new HistoryEntry
                {
                    rawLine = line,
                    dedupeKey = key,
                    ticks = ticks
                };
            }
        }
    }

    static int MergeMonotonicCounter(int baseValue, int localValue, int cloudValue, bool hasBase, int floorValue)
    {
        long merged;
        if (hasBase)
        {
            long localDelta = Math.Max(0, localValue - baseValue);
            long cloudDelta = Math.Max(0, cloudValue - baseValue);
            merged = (long)baseValue + localDelta + cloudDelta;
            merged = Math.Max(merged, Math.Max(localValue, cloudValue));
        }
        else
        {
            merged = Math.Max(localValue, cloudValue);
        }
        merged = Math.Max(merged, floorValue);
        return merged > int.MaxValue ? int.MaxValue : (int)Math.Max(0, merged);
    }

    static int MergeCoins(int baseCoins, int localCoins, int cloudCoins, bool hasBase, long localTicks, long cloudTicks)
    {
        if (hasBase)
        {
            long localDelta = (long)localCoins - baseCoins;
            long combined = (long)cloudCoins + localDelta;
            if (combined < 0) return 0;
            return combined > int.MaxValue ? int.MaxValue : (int)combined;
        }

        // 沒有共同基準時（首次從舊版升級或離線新裝置合併）：
        // 若兩邊都有修改，採較新的時間戳，避免重複累加初始 1000 金幣。
        if (localCoins == DefaultStartingCoins && cloudCoins != DefaultStartingCoins) return cloudCoins;
        if (cloudCoins == DefaultStartingCoins && localCoins != DefaultStartingCoins) return localCoins;
        return localTicks >= cloudTicks ? localCoins : cloudCoins;
    }

    static string MergeCustomQuestions(string baseJson, string localJson, string cloudJson, bool localIsNewer)
    {
        bool baseEmpty = string.IsNullOrWhiteSpace(baseJson);
        bool localEmpty = string.IsNullOrWhiteSpace(localJson);
        bool cloudEmpty = string.IsNullOrWhiteSpace(cloudJson);
        if (localEmpty && cloudEmpty) return "";
        if (string.Equals(localJson, cloudJson, StringComparison.Ordinal)) return cloudJson;
        if (baseEmpty)
        {
            if (localEmpty) return cloudJson;
            if (cloudEmpty) return localJson;
        }

        try
        {
            CustomQuestionWrapper cloudWrap = !cloudEmpty ? JsonUtility.FromJson<CustomQuestionWrapper>(cloudJson) : null;
            CustomQuestionWrapper localWrap = !localEmpty ? JsonUtility.FromJson<CustomQuestionWrapper>(localJson) : null;
            CustomQuestionWrapper baseWrap = !baseEmpty ? JsonUtility.FromJson<CustomQuestionWrapper>(baseJson) : null;

            var baseById = new Dictionary<string, string>(StringComparer.Ordinal);
            if (baseWrap?.questions != null)
            {
                foreach (QuestionBank.Question q in baseWrap.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id))
                        baseById[q.id] = JsonUtility.ToJson(q);
            }

            var cloudById = new Dictionary<string, QuestionBank.Question>(StringComparer.Ordinal);
            if (cloudWrap?.questions != null)
            {
                foreach (QuestionBank.Question q in cloudWrap.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id))
                        cloudById[q.id] = q;
            }

            var localById = new Dictionary<string, QuestionBank.Question>(StringComparer.Ordinal);
            if (localWrap?.questions != null)
            {
                foreach (QuestionBank.Question q in localWrap.questions)
                    if (q != null && !string.IsNullOrEmpty(q.id))
                        localById[q.id] = q;
            }

            var allIds = new HashSet<string>(cloudById.Keys, StringComparer.Ordinal);
            allIds.UnionWith(localById.Keys);

            var merged = new Dictionary<string, QuestionBank.Question>(StringComparer.Ordinal);
            foreach (string id in allIds)
            {
                bool hasCloud = cloudById.TryGetValue(id, out QuestionBank.Question cloudQ);
                bool hasLocal = localById.TryGetValue(id, out QuestionBank.Question localQ);
                bool inBase = baseById.TryGetValue(id, out string baseSerialized);

                if (hasCloud && hasLocal)
                {
                    string localSerialized = JsonUtility.ToJson(localQ);
                    string cloudSerialized = JsonUtility.ToJson(cloudQ);
                    if (string.Equals(localSerialized, cloudSerialized, StringComparison.Ordinal))
                    {
                        merged[id] = cloudQ;
                        continue;
                    }

                    bool localChanged = !inBase || !string.Equals(localSerialized, baseSerialized, StringComparison.Ordinal);
                    bool cloudChanged = !inBase || !string.Equals(cloudSerialized, baseSerialized, StringComparison.Ordinal);

                    if (localChanged && !cloudChanged) merged[id] = localQ;
                    else if (!localChanged && cloudChanged) merged[id] = cloudQ;
                    else merged[id] = localIsNewer ? localQ : cloudQ;
                }
                else if (hasCloud)
                {
                    if (!inBase)
                    {
                        merged[id] = cloudQ;
                    }
                    else
                    {
                        // 原本在基準內，本機已刪除：若雲端未改動則套用刪除；若雲端也有改動則依較新端決定。
                        bool cloudChanged = !string.Equals(JsonUtility.ToJson(cloudQ), baseSerialized, StringComparison.Ordinal);
                        if (cloudChanged && !localIsNewer)
                            merged[id] = cloudQ;
                    }
                }
                else if (hasLocal)
                {
                    if (!inBase)
                    {
                        merged[id] = localQ;
                    }
                    else
                    {
                        // 原本在基準內，雲端已刪除：若本機未改動則套用刪除；若本機也有改動則依較新端決定。
                        bool localChanged = !string.Equals(JsonUtility.ToJson(localQ), baseSerialized, StringComparison.Ordinal);
                        if (localChanged && localIsNewer)
                            merged[id] = localQ;
                    }
                }
            }

            if (merged.Count == 0) return "";
            QuestionBank.Question[] ordered = merged.Values
                .OrderBy(q => q.id, StringComparer.Ordinal)
                .ToArray();
            return JsonUtility.ToJson(new CustomQuestionWrapper { questions = ordered }, true);
        }
        catch
        {
            return localIsNewer ? localJson : cloudJson;
        }
    }

    static string MergeScalarLww(
        string baseValue,
        string localValue,
        string cloudValue,
        long localTicks,
        long cloudTicks,
        string localDeviceId,
        string cloudDeviceId,
        bool preferNonEmpty,
        out long winnerTicks)
    {
        localValue = localValue ?? "";
        cloudValue = cloudValue ?? "";

        if (string.Equals(localValue, cloudValue, StringComparison.Ordinal))
        {
            winnerTicks = Math.Max(localTicks, cloudTicks);
            return localValue;
        }

        if (preferNonEmpty)
        {
            if (string.IsNullOrWhiteSpace(localValue) && !string.IsNullOrWhiteSpace(cloudValue))
            {
                winnerTicks = cloudTicks;
                return cloudValue;
            }
            if (!string.IsNullOrWhiteSpace(localValue) && string.IsNullOrWhiteSpace(cloudValue))
            {
                winnerTicks = localTicks;
                return localValue;
            }
        }

        if (baseValue != null)
        {
            bool localChanged = !string.Equals(localValue, baseValue, StringComparison.Ordinal);
            bool cloudChanged = !string.Equals(cloudValue, baseValue, StringComparison.Ordinal);
            if (localChanged && !cloudChanged)
            {
                winnerTicks = Math.Max(localTicks, cloudTicks + 1);
                return localValue;
            }
            if (!localChanged && cloudChanged)
            {
                winnerTicks = cloudTicks;
                return cloudValue;
            }
        }

        if (localTicks > cloudTicks)
        {
            winnerTicks = localTicks;
            return localValue;
        }
        if (cloudTicks > localTicks)
        {
            winnerTicks = cloudTicks;
            return cloudValue;
        }

        // 時間戳完全相同時，以裝置 ID 字典序決定唯一結果，確保所有裝置收斂一致。
        bool localWinsTie = string.CompareOrdinal(localDeviceId ?? "", cloudDeviceId ?? "") >= 0;
        winnerTicks = localTicks;
        return localWinsTie ? localValue : cloudValue;
    }

    static long GetNicknameTicks(GoogleAccountManager.CloudSaveEnvelope env)
    {
        if (env == null) return 0;
        if (env.fieldTimestamps != null && env.fieldTimestamps.nicknameTicks > 0)
            return env.fieldTimestamps.nicknameTicks;
        return env.updatedUtcTicks;
    }

    static long GetPetTicks(GoogleAccountManager.CloudSaveEnvelope env)
    {
        if (env == null) return 0;
        if (env.fieldTimestamps != null && env.fieldTimestamps.petTicks > 0)
            return env.fieldTimestamps.petTicks;
        return env.updatedUtcTicks;
    }

    static long GetSubjectTicks(GoogleAccountManager.CloudSaveEnvelope env)
    {
        if (env == null) return 0;
        if (env.fieldTimestamps != null && env.fieldTimestamps.subjectTicks > 0)
            return env.fieldTimestamps.subjectTicks;
        return env.updatedUtcTicks;
    }

    static string NormalizeSubject(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "全部科目" : value;
    }
}
