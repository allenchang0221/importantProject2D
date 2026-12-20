using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using JsonUtility = UnityEngine.JsonUtility;
using SaveData = saveCode.SaveData;

/// <summary>還原碼格式獨立於玩家資料版本。EQ2 使用固定欄位順序，EQ1 保留舊版讀取方式。</summary>
internal static class SaveCodeCodec
{
    public const string Prefix = "EQ2-";
    public const string LegacyPrefix = "EQ1-";
    const int CheckBytes = 8;
    const int Bits = 14;
    const int Mask = (1 << Bits) - 1;
    const int FirstChar = 0x4E00;

    public static string Encode(SaveData data)
    {
        using (var buffer = new MemoryStream())
        {
            using (var stream = new DeflateStream(buffer, System.IO.Compression.CompressionLevel.Optimal, true))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(data.version);
                writer.Write(data.created ?? "");
                writer.Write(data.nickname ?? "");
                writer.Write(data.coins);
                writer.Write(data.dex ?? "");
                writer.Write(data.backpack ?? "");
                writer.Write(data.subjectSelection ?? "全部科目");
                writer.Write(data.legacySubjectSelection ?? data.subjectSelection ?? "全部科目");
                WriteHistory(writer, data.history ?? "");
                writer.Write(data.customQuestions ?? "");
                if (data.version >= 3) writer.Write(data.pet ?? "");
                if (data.version >= 4)
                {
                    writer.Write(data.totalCorrect);
                    writer.Write(data.totalAnswered);
                }
                if (data.version >= 5) writer.Write(data.accountCreatedUtcTicks);
            }

            // 檢查複製途中漏字、改字或被截斷的情形，避免還原不完整的資料。
            using (var sha = SHA256.Create())
            {
                byte[] check = sha.ComputeHash(buffer.GetBuffer(), 0, (int)buffer.Length);
                buffer.Write(check, 0, CheckBytes);
            }
            return Pack(buffer.GetBuffer(), (int)buffer.Length);
        }
    }

    public static SaveData Decode(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim();
        if (code.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            return DecodeLegacy(code.Substring(LegacyPrefix.Length));
        if (!code.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        byte[] bytes = Unpack(code);
        if (bytes == null || bytes.Length <= CheckBytes) return null;
        int length = bytes.Length - CheckBytes;
        using (var sha = SHA256.Create())
        {
            byte[] check = sha.ComputeHash(bytes, 0, length);
            for (int i = 0; i < CheckBytes; i++)
                if (bytes[length + i] != check[i]) return null;
        }

        using (var buffer = new MemoryStream(bytes, 0, length, false))
        using (var stream = new DeflateStream(buffer, CompressionMode.Decompress))
        using (var reader = new BinaryReader(stream, Encoding.UTF8))
        {
            var data = new SaveData
            {
                version = reader.ReadInt32(),
                created = reader.ReadString(),
                nickname = reader.ReadString(),
                coins = reader.ReadInt32(),
                dex = reader.ReadString(),
                backpack = reader.ReadString(),
                subjectSelection = reader.ReadString(),
                legacySubjectSelection = reader.ReadString(),
                history = ReadHistory(reader),
                customQuestions = reader.ReadString()
            };
            if (data.version >= 3) data.pet = reader.ReadString();
            if (data.version >= 4)
            {
                data.totalCorrect = reader.ReadInt32();
                data.totalAnswered = reader.ReadInt32();
            }
            if (data.version >= 5) data.accountCreatedUtcTicks = reader.ReadInt64();
            return stream.ReadByte() == -1 ? data : null;
        }
    }

    static SaveData DecodeLegacy(string payload)
    {
        if (payload.Any(char.IsWhiteSpace))
            payload = new string(payload.Where(c => !char.IsWhiteSpace(c)).ToArray());
        using (var buffer = new MemoryStream(Convert.FromBase64String(payload)))
        using (var stream = new GZipStream(buffer, CompressionMode.Decompress))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            return JsonUtility.FromJson<SaveData>(reader.ReadToEnd());
    }

    // 做題紀錄依時間倒序。把每筆 18 位數的 ticks 改存為與前一筆的差值，
    // 再把相同位元組位置放在一起，讓 Deflate 壓縮連續的高位零值。
    static void WriteHistory(BinaryWriter writer, string history)
    {
        string[] rows = history.Split('\n');
        var times = new byte[rows.Length * sizeof(long)];
        long previous = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            string[] fields = rows[i].Split('\t');
            if (fields.Length < 4 ||
                !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                fields[3] != ticks.ToString(CultureInfo.InvariantCulture))
            {
                // 空紀錄或非標準格式原樣寫入。
                writer.Write(false);
                writer.Write(history);
                return;
            }
            long delta = previous - ticks;
            previous = ticks;
            for (int b = 0; b < sizeof(long); b++)
                times[b * rows.Length + i] = unchecked((byte)(delta >> (8 * b)));
            fields[3] = "";
            rows[i] = string.Join("\t", fields);
        }
        writer.Write(true);
        writer.Write(string.Join("\n", rows));
        writer.Write(times);
    }

    static string ReadHistory(BinaryReader reader)
    {
        bool hasTimes = reader.ReadBoolean();
        string history = reader.ReadString();
        if (!hasTimes) return history;
        string[] rows = history.Split('\n');
        int size = checked(rows.Length * sizeof(long));
        byte[] times = reader.ReadBytes(size);
        if (times.Length != size) throw new EndOfStreamException();
        long ticks = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            long delta = 0;
            for (int b = 0; b < sizeof(long); b++)
                delta |= (long)times[b * rows.Length + i] << (8 * b);
            ticks = checked(ticks - delta);
            string[] fields = rows[i].Split('\t');
            if (fields.Length < 4 || fields[3] != "") throw new InvalidDataException();
            fields[3] = ticks.ToString(CultureInfo.InvariantCulture);
            rows[i] = string.Join("\t", fields);
        }
        return string.Join("\n", rows);
    }

    // 每個漢字存 14 位元。前綴後的英文字母標記末字補了幾個零位元。
    static string Pack(byte[] bytes, int length)
    {
        int bitLength = checked(length * 8);
        int count = (bitLength + Bits - 1) / Bits;
        var result = new StringBuilder(Prefix.Length + 1 + count);
        result.Append(Prefix).Append((char)('A' + count * Bits - bitLength));
        int bits = 0, value = 0;
        for (int i = 0; i < length; i++)
        {
            value = (value << 8) | bytes[i];
            bits += 8;
            if (bits < Bits) continue;
            bits -= Bits;
            result.Append((char)(FirstChar + ((value >> bits) & Mask)));
        }
        if (bits != 0) result.Append((char)(FirstChar + ((value << (Bits - bits)) & Mask)));
        return result.ToString();
    }

    static byte[] Unpack(string code)
    {
        int offset = Prefix.Length;
        while (offset < code.Length && char.IsWhiteSpace(code[offset])) offset++;
        if (offset >= code.Length) return null;
        int padding = code[offset++] - 'A';
        if (padding < 0 || padding >= Bits) return null;
        int count = 0;
        for (int i = offset; i < code.Length; i++)
            if (!char.IsWhiteSpace(code[i])) count++;
        int bitLength = checked(count * Bits - padding);
        if (bitLength <= 0 || bitLength % 8 != 0) return null;
        var result = new byte[bitLength / 8];
        int bits = 0, value = 0, written = 0;
        for (int i = offset; i < code.Length; i++)
        {
            if (char.IsWhiteSpace(code[i])) continue;
            int digit = code[i] - FirstChar;
            if (digit < 0 || digit > Mask) return null;
            value = (value << Bits) | digit;
            bits += Bits;
            while (bits >= 8 && written < result.Length)
            {
                bits -= 8;
                result[written++] = (byte)(value >> bits);
            }
        }
        return bits == padding && (value & ((1 << padding) - 1)) == 0 ? result : null;
    }
}
