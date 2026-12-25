using System.Text;

namespace LegacyScan;

internal sealed class Markdown
{
    private readonly StringBuilder _text = new();

    public void Title(int level, string text) => _text.Append('#', level).Append(' ').Append(OneLine(text)).Append("\n\n");

    public void Line(string text) => _text.Append(text).Append("\n\n");

    public void List(IReadOnlyList<string> items, int max)
    {
        if (items.Count == 0) return;
        foreach (var item in items.Take(max)) _text.Append("- ").Append(OneLine(item)).Append('\n');
        if (items.Count > max) _text.Append($"- …還有 {items.Count - max} 個，完整清單在 scan.json\n");
        _text.Append('\n');
    }

    public void Table(string[] header, IEnumerable<string[]> rows)
    {
        Row(header);
        Row(header.Select(_ => "---"));
        foreach (var row in rows) Row(row.Select(Cell));
        _text.Append('\n');
    }

    public void CodeBlock(string language, string text)
    {
        // 內容本身有 ``` 時，外框要更長
        var fence = text.Contains("```") ? "``````" : "```";
        _text.Append($"{fence}{language}\n{text}\n{fence}\n\n");
    }

    private void Row(IEnumerable<string> cells) => _text.Append("| ").AppendJoin(" | ", cells).Append(" |\n");

    // 控制項文字來自舊程式，可能含有會弄壞表格的符號
    private static string Cell(string text) => OneLine(text).Replace("|", "\\|").Replace("<", "&lt;");

    private static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    public override string ToString() => _text.ToString();
}
