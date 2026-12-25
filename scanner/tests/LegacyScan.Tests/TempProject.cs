using System.Text;

namespace LegacyScan.Tests;

/// <summary>在暫存資料夾放幾個檔案，掃描後刪掉。</summary>
internal sealed class TempProject : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("legacy-scan-").FullName;

    public TempProject File(string path, string content, Encoding? encoding = null)
    {
        var full = Path.Combine(Folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content, encoding ?? new UTF8Encoding(false));
        return this;
    }

    public static ScanResult Scan(string path, string content)
    {
        using var project = new TempProject().File(path, content);
        return Scanner.Scan(project.Folder);
    }

    /// <summary>把程式碼放進一個表單的 btnRun_Click 裡再掃描。</summary>
    public static ScanResult ScanHandler(string body, string members = "") => Scan("RunForm.cs", $$"""
        using System.Windows.Forms;
        public class RunForm : Form
        {
            private Button btnRun;
            public RunForm() { this.btnRun.Click += new System.EventHandler(this.btnRun_Click); }
            private void btnRun_Click(object sender, System.EventArgs e) { {{body}} }
            {{members}}
        }
        """);

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
