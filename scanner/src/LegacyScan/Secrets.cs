using System.Text.RegularExpressions;

namespace LegacyScan;

/// <summary>找出寫死的密碼，並在輸出前遮掉。結果只記位置，不記內容。</summary>
internal static partial class Secrets
{
    [GeneratedRegex(@"\b(password|passwd|pwd)(\s*=\s*)(?![{:@])('[^']*'|""[^""]*""|[^;'""<>&\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\b(data source|server|user id|uid|initial catalog|host)\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionString();

    [GeneratedRegex(@"\b(identified\s+by\s+)(?![{:@])(""[^""]*""|[^\s;]+)", RegexOptions.IgnoreCase)]
    private static partial Regex IdentifiedBy();

    [GeneratedRegex(@"password|passwd|pwd", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"<add\s[^>]*\bkey\s*=\s*""([^""]*)""[^>]*\bvalue\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppSetting();

    public static string Mask(string text)
    {
        var isConnection = ConnectionString().IsMatch(text);
        text = Assignment().Replace(text, m =>
            // SQL 裡的 A.PWD = B.PWD 是欄位比較，只有加了引號或是連線字串才遮
            isConnection || m.Groups[3].Value[0] is '\'' or '"' ? m.Groups[1].Value + m.Groups[2].Value + "***" : m.Value);
        return IdentifiedBy().Replace(text, "$1***");
    }

    [GeneratedRegex(@"(\w*(?:password|passwd|pwd)\w*(?:\s+As\s+String)?\s*=\s*)""[^""]+""", RegexOptions.IgnoreCase)]
    private static partial Regex HardCoded();

    /// <summary>遮掉一行原始碼或設定檔裡的密碼。寧可多遮。</summary>
    public static string MaskSource(string line)
    {
        line = AppSetting().Replace(Mask(line), m => SecretName().IsMatch(m.Groups[1].Value) ? m.Value.Replace($"\"{m.Groups[2].Value}\"", "\"***\"") : m.Value);
        return HardCoded().Replace(line, "$1\"***\"");
    }

    /// <summary>程式中的字串是否帶有寫死的密碼。</summary>
    public static bool IsConnectionWithPassword(string text) =>
        ConnectionString().IsMatch(text) && Assignment().IsMatch(text);

    /// <summary>像 password = "abc" 這樣，把固定文字指定給看起來是密碼的變數。</summary>
    public static bool IsHardCoded(string variable, string value) =>
        SecretName().IsMatch(variable) && value.Length > 0 && !value.Any(char.IsWhiteSpace)
        && !value.Contains('{') && value.Any(c => c != '*') && !SecretName().IsMatch(value);

    public static IEnumerable<SecretFact> InConfig(SourceFile file)
    {
        var lines = file.Text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsConnectionWithPassword(lines[i]))
                yield return new SecretFact(file.Path, i + 1, "連線字串含密碼");
            else if (AppSetting().Matches(lines[i]).Any(m => IsHardCoded(m.Groups[1].Value, m.Groups[2].Value)))
                yield return new SecretFact(file.Path, i + 1, "設定值疑似密碼");
        }
    }
}
