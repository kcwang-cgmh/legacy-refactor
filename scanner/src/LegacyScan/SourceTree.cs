using System.Text;

namespace LegacyScan;

internal enum FileEncoding { Utf8, Utf16, Big5, Uncertain }

internal sealed record SourceFile(string Path, string Text, FileEncoding Encoding);

/// <summary>列出並讀取舊專案的檔案。只讀不寫。</summary>
internal sealed class SourceTree
{
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "packages", "node_modules", ".git", ".svn", ".hg", ".vs", ".vscode", "TestResults",
    };

    private readonly string _root;

    static SourceTree() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public SourceTree(string root)
    {
        _root = System.IO.Path.GetFullPath(root);
        Collect(new DirectoryInfo(_root));
        Files.Sort(StringComparer.Ordinal);
    }

    /// <summary>相對路徑，一律用斜線。</summary>
    public List<string> Files { get; } = [];

    public List<string> Unreadable { get; } = [];

    public IEnumerable<string> WithExtension(params string[] extensions) =>
        Files.Where(f => extensions.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));

    public SourceFile? Read(string relativePath)
    {
        try
        {
            var (text, encoding) = Decode(File.ReadAllBytes(System.IO.Path.Combine(_root, relativePath)));
            return new SourceFile(relativePath, text, encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Unreadable.Add(relativePath);
            return null;
        }
    }

    /// <summary>有 BOM 就照 BOM；沒有的話先當 UTF-8，不合法再當 Big5。</summary>
    internal static (string Text, FileEncoding Encoding) Decode(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), FileEncoding.Utf8);
        if (bytes is [0xFF, 0xFE, ..]) return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), FileEncoding.Utf16);
        if (bytes is [0xFE, 0xFF, ..]) return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), FileEncoding.Utf16);

        if (TryDecode(new UTF8Encoding(false, throwOnInvalidBytes: true), bytes) is { } utf8) return (utf8, FileEncoding.Utf8);

        var strictBig5 = Encoding.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        // 正常的 Big5 文字不會有控制字元；有的話多半是西歐編碼，例如 0x80 是歐元符號
        if (TryDecode(strictBig5, bytes) is { } big5)
            return big5.Any(c => c is >= '\u0080' and <= '\u009F') ? (Encoding.GetEncoding(1252).GetString(bytes), FileEncoding.Uncertain) : (big5, FileEncoding.Big5);

        return (Encoding.GetEncoding(950).GetString(bytes), FileEncoding.Uncertain);
    }

    private static string? TryDecode(Encoding encoding, byte[] bytes)
    {
        try { return encoding.GetString(bytes); }
        catch (DecoderFallbackException) { return null; }
    }

    private void Collect(DirectoryInfo folder)
    {
        try
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                // 不跟著捷徑或連結走，避免繞圈或跑到專案外面
                if (entry.LinkTarget is not null) continue;
                if (entry is DirectoryInfo sub)
                {
                    if (!SkippedFolders.Contains(sub.Name)) Collect(sub);
                }
                else
                {
                    Files.Add(Relative(entry.FullName));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Unreadable.Add(Relative(folder.FullName));
        }
    }

    private string Relative(string fullPath) => System.IO.Path.GetRelativePath(_root, fullPath).Replace('\\', '/');
}
