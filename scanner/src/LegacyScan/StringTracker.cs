using System.Text;
using System.Text.RegularExpressions;

namespace LegacyScan;

/// <summary>一個字串運算式攤平後的樣子。HasText 為 false 代表裡面沒有任何固定文字。</summary>
internal readonly record struct FlatText(string Text, bool HasText, bool IsDynamic)
{
    public static FlatText Fixed(string text) => new(text, true, false);

    /// <summary>執行時才知道的內容，用 {運算式} 表示。</summary>
    public static FlatText Unknown(string expression)
    {
        var name = string.Join(' ', expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace("{", "(").Replace("}", ")");
        return new("{" + (name.Length > 40 ? name[..40] + "…" : name) + "}", false, true);
    }

    /// <summary>把 string.Format 的 {0}、{1} 換成實際的運算式。</summary>
    public FlatText Format(IEnumerable<string> values)
    {
        var all = values.ToList();
        var text = Regex.Replace(Text, @"\{(\d+)(,[^}]*)?(:[^}]*)?\}", m => int.Parse(m.Groups[1].Value) is var i && i < all.Count ? all[i] : m.Value);
        return this with { Text = text, IsDynamic = IsDynamic || all.Count > 0 };
    }

    public static FlatText operator +(FlatText a, FlatText b) =>
        new(a.Text + b.Text, a.HasText || b.HasText, a.IsDynamic || b.IsDynamic);
}

/// <summary>把同一個變數分好幾行組出來的字串接回去，例如 sql = "…"; sql += "…";</summary>
internal sealed class StringTracker(List<StringSite> output, StringComparer names)
{
    private sealed class Pending
    {
        public required int Line { get; init; }
        public required int Start { get; init; }
        public StringBuilder Text { get; } = new();
        public bool HasText { get; set; }
        public bool IsDynamic { get; set; }
        public bool IsConditional { get; set; }
    }

    private readonly Dictionary<string, Pending> _pending = new(names);

    public void Assign(string target, FlatText value, int line, int position)
    {
        Finish(target);
        var pending = new Pending { Line = line, Start = position };
        _pending[target] = pending;
        Add(pending, value);
    }

    /// <param name="branchStart">外層最近的 if／迴圈開始位置；比變數起點還後面，代表這段不一定會接上。</param>
    public void Append(string target, FlatText value, int line, int position, int? branchStart)
    {
        if (!_pending.TryGetValue(target, out var pending))
        {
            if (!value.HasText) return;
            _pending[target] = pending = new Pending { Line = line, Start = position };
        }
        Add(pending, value);
        if (branchStart > pending.Start) pending.IsConditional = true;
    }

    public void Standalone(FlatText value, int line)
    {
        if (value.HasText) output.Add(new StringSite(value.Text, line, value.IsDynamic, false, null));
    }

    public string? Current(string target) =>
        _pending.TryGetValue(target, out var pending) && pending is { HasText: true, IsDynamic: false } ? pending.Text.ToString() : null;

    public void FinishAll()
    {
        foreach (var target in _pending.Keys.ToList()) Finish(target);
    }

    private void Finish(string target)
    {
        if (_pending.Remove(target, out var p) && p.HasText)
            output.Add(new StringSite(p.Text.ToString(), p.Line, p.IsDynamic, p.IsConditional, target));
    }

    private static void Add(Pending pending, FlatText value)
    {
        pending.Text.Append(value.Text);
        pending.HasText |= value.HasText;
        pending.IsDynamic |= value.IsDynamic;
    }
}
