namespace LegacyScan;

/// <summary>把檢查結果寫成總覽，讓人一眼看出進度和要修正的地方。</summary>
internal static class SpecOverview
{
    public const string FileName = "總覽.md";
    public const string Marker = "<!-- 由 legacy-scan check 產生，重新檢查時會覆蓋 -->";

    public static string Write(SpecCheckResult check, string source, DateOnly today)
    {
        var md = new Markdown();
        md.Line(Marker);
        md.Title(1, $"規格總覽：{source}");
        md.Line($"> 檢查日期：{today:yyyy-MM-dd}  \n> 遺漏由程式比對。規則寫得對不對，仍然要由同仁確認。");

        md.Title(2, "功能");
        if (check.Specs.Count == 0) md.Line("還沒有任何規格。");
        else md.Table(["功能", "狀態", "處理方式", "待回答", "待實測", "要修正"], check.Specs.Select(s => new[]
        {
            $"[{s.Title}]({Uri.EscapeDataString(s.Name)})", s.Status, s.Handling,
            Count(s.QuestionRows.Count(q => !q.IsAnswered)),
            Count(s.RuleRows.Count(r => r.Certainty == SpecFile.TryIt)),
            Count(check.Problems.Count(p => p.Spec == s.Name)),
        }));

        Section("❌ 要修正", check.Problems);
        if (check.NotCovered.Count > 0) { md.Title(2, $"還沒整理（{check.NotCovered.Count}）"); md.List(check.NotCovered, int.MaxValue); }
        Section("提醒", check.Hints);
        return md.ToString();

        void Section(string title, IReadOnlyList<(string Spec, string Text)> items)
        {
            if (items.Count == 0) return;
            md.Title(2, $"{title}（{items.Count}）");
            foreach (var group in items.GroupBy(i => i.Spec)) { md.Line($"**{group.Key}**"); md.List(group.Select(i => i.Text).ToList(), int.MaxValue); }
        }
    }

    private static string Count(int count) => count == 0 ? "" : count.ToString();
}
