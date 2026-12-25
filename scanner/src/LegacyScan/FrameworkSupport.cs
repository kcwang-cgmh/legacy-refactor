namespace LegacyScan;

/// <summary>.NET Framework 各版本的支援期限，來源是微軟的生命週期頁面。</summary>
internal static class FrameworkSupport
{
    private static readonly Dictionary<string, DateOnly> EndDates = new()
    {
        ["2.0"] = new(2011, 7, 12),
        ["3.0"] = new(2011, 7, 12),
        ["3.5"] = new(2029, 1, 9),
        ["4.0"] = new(2016, 1, 12),
        ["4.5"] = new(2016, 1, 12),
        ["4.5.1"] = new(2016, 1, 12),
        ["4.5.2"] = new(2022, 4, 26),
        ["4.6"] = new(2022, 4, 26),
        ["4.6.1"] = new(2022, 4, 26),
        ["4.6.2"] = new(2027, 1, 12),
    };

    public static string Describe(string? framework, DateOnly today)
    {
        const string prefix = ".NET Framework ";
        if (framework is null) return "專案檔沒有寫";
        if (!framework.StartsWith(prefix, StringComparison.Ordinal)) return "";
        if (!EndDates.TryGetValue(framework[prefix.Length..], out var end)) return "仍支援，未公布終止日期";
        return end < today ? $"❌ 已於 {end:yyyy-MM-dd} 終止支援"
            : end < today.AddYears(1) ? $"⚠️ 將於 {end:yyyy-MM-dd} 終止支援"
            : $"支援到 {end:yyyy-MM-dd}";
    }
}
