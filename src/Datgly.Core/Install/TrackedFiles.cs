using System.Text;
using System.Text.Json.Serialization;

namespace Datgly.Core.Install;

/// <summary>
/// What a file held before install touched it and what install left in it, as base64 bytes, so uninstall
/// can put back the exact original as long as nobody edited the file in between.
/// The field names match the projects.json that the old PowerShell scripts wrote.
/// </summary>
public class FileRecord
{
    [JsonPropertyName("existed")] public bool Existed { get; set; }
    [JsonPropertyName("before")] public string? Before { get; set; }
    [JsonPropertyName("after")] public string? After { get; set; }
    [JsonPropertyName("restorable")] public bool Restorable { get; set; }
}

/// <summary>The record of .git/info/exclude, which also knows which lines install added.</summary>
public sealed class ExcludeRecord : FileRecord
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("lines")] public List<string> Lines { get; set; } = [];
    [JsonPropertyName("added")] public List<string> Added { get; set; } = [];
}

/// <summary>Reads, writes and restores files byte for byte.</summary>
public static class TrackedFiles
{
    public static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Latin-1 maps every byte to one char, so UTF-8 and ANSI text survive a round trip untouched.</summary>
    public static readonly Encoding Latin1 = Encoding.Latin1;

    public static byte[]? ReadBytes(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;

    public static string? Base64(byte[]? bytes) => bytes is null ? null : Convert.ToBase64String(bytes);

    /// <summary>An encoding that gives back the same bytes after decoding and encoding (BOM included).</summary>
    public static Encoding ByteEncoding(byte[]? bytes)
    {
        if (bytes is { Length: >= 2 })
        {
            if (bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode;
            if (bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode;
        }
        return Latin1;
    }

    /// <summary>The text of a file in its byte-preserving encoding, or "" if it does not exist.</summary>
    public static string ReadText(string path)
    {
        var bytes = ReadBytes(path);
        return bytes is null ? "" : ByteEncoding(bytes).GetString(bytes);
    }

    public static FileRecord NewRecord(string path, bool alreadyHasOurs)
    {
        var bytes = ReadBytes(path);
        return new FileRecord { Existed = bytes is not null, Before = Base64(bytes), Restorable = !alreadyHasOurs };
    }

    public static ExcludeRecord NewExcludeRecord(string path)
    {
        var bytes = ReadBytes(path);
        return new ExcludeRecord { Existed = bytes is not null, Before = Base64(bytes), Restorable = true, Path = path };
    }

    /// <summary>Writes a file and remembers what was written. If someone else edited it since, it is no longer restorable.</summary>
    public static void Write(FileRecord record, string path, byte[] bytes)
    {
        var current = Base64(ReadBytes(path));
        var expected = record.After ?? record.Before;
        if (current != expected) record.Restorable = false;
        var next = Base64(bytes);
        if (current != next)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        record.After = next;
    }

    /// <summary>Puts the original bytes back if the file is still what install left. Returns false if it is not.</summary>
    public static bool Restore(FileRecord? record, string path)
    {
        if (record is null || !record.Restorable || record.After is null) return false;
        if (Base64(ReadBytes(path)) != record.After) return false;
        if (record.Existed) File.WriteAllBytes(path, Convert.FromBase64String(record.Before ?? ""));
        else File.Delete(path);
        return true;
    }

    /// <summary>After a change that is ours (an update), the file still counts as what install left.</summary>
    public static void WriteOurs(FileRecord? record, string path, byte[] bytes)
    {
        var current = Base64(ReadBytes(path));
        if (record is not null && record.Restorable && current == record.After)
            record.After = Base64(bytes);
        File.WriteAllBytes(path, bytes);
    }
}
