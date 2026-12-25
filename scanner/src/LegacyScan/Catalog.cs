namespace LegacyScan;

/// <summary>WinForms 與常見第三方元件的對照表。要支援新的元件時，多半只需要改這裡。</summary>
internal static class Catalog
{
    public static readonly HashSet<string> FormBases = Names(
        "Form XtraForm RibbonForm FluentDesignForm MetroForm MaterialForm KryptonForm RadForm RadRibbonForm ShapedForm C1RibbonForm DockContent Office2007Form OfficeForm SfForm UIForm");

    public static readonly HashSet<string> UserControlBases = Names("UserControl XtraUserControl KryptonUserControl ContainerControl ScrollableControl");

    /// <summary>也會有 InitializeComponent，但不是畫面。</summary>
    public static readonly HashSet<string> NotForms = Names("Component ServiceBase Installer XtraReport ReportClass Page Window MasterPage DataSet TypedTableBase");

    public static readonly HashSet<string> ButtonTypes = Names(
        "Button SimpleButton ToolStripButton ToolStripMenuItem ToolStripSplitButton MenuItem LinkLabel BarButtonItem BarLargeButtonItem KryptonButton RadButton UltraButton C1Button MetroButton ButtonX");

    public static readonly HashSet<string> GridTypes = Names(
        "DataGridView DataGrid GridControl GridView BandedGridView UltraGrid RadGridView C1FlexGrid C1TrueDBGrid FpSpread VSFlexGrid AxMSHFlexGrid AxMSFlexGrid AxVSFlexGrid KryptonDataGridView MetroGrid SfDataGrid");

    public static readonly HashSet<string> UserEvents = Names(
        "Click ItemClick DoubleClick MouseClick MouseDoubleClick LinkClicked ButtonClick ButtonPressed DropDownItemClicked CellClick CellContentClick CellDoubleClick CellMouseDoubleClick RowHeaderMouseDoubleClick NodeMouseDoubleClick NodeMouseClick ItemActivate RowClick RowCellClick KeyDown KeyPress KeyUp DragDrop");

    public static readonly HashSet<string> OtherEvents = Names(
        "Load Shown Activated Deactivate FormClosing FormClosed Closing Closed Tick Elapsed DoWork RunWorkerCompleted ProgressChanged TextChanged SelectedIndexChanged SelectedValueChanged SelectionChanged CheckedChanged CheckStateChanged ValueChanged EditValueChanged Leave Enter Validating Validated PrintPage BeginPrint EndPrint DataReceived CellValueChanged CellEndEdit CellFormatting RowEnter");

    public static readonly HashSet<string> GridEditEvents = Names(
        "CellBeginEdit CellEndEdit CellValueChanged CellValidating CellValidated CellParsing EditingControlShowing CurrentCellDirtyStateChanged RowValidating UserAddedRow UserDeletingRow UserDeletedRow DefaultValuesNeeded ValidateRow InitNewRow");

    /// <summary>呼叫這些方法時，實際執行的是事件裡的程式。</summary>
    public static readonly Dictionary<string, string[]> RaisesEvents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RunWorkerAsync"] = ["DoWork", "RunWorkerCompleted"],
        ["PerformClick"] = ["Click"],
        ["Start"] = ["Tick", "Elapsed"],
        ["Print"] = ["PrintPage", "BeginPrint", "EndPrint"],
    };

    public sealed record Feature(string Category, string Advice, HashSet<string> Types, string[] Namespaces);

    public const string Native = "原生 DLL";
    public const string WindowsApi = "Windows API";
    public const string CardReader = "讀卡機";
    public const string ActiveX = "ActiveX／COM 元件";
    public const string Office = "操作 Office";
    public const string ClickOnce = "ClickOnce 部署";
    /// <summary>MessageBox.Show(…) 或 VB 的 MsgBox(…)。</summary>
    public static bool ShowsMessage(string target) =>
        target.EndsWith("MessageBox.Show", StringComparison.Ordinal) || target.Equals("MsgBox", StringComparison.OrdinalIgnoreCase);

    public const string Process = "執行外部程式";
    public const string WindowsUser = "Windows 登入帳號";
    public const string LocalFiles = "讀寫本機檔案";

    public static readonly Feature[] Features =
    [
        new("列印", "由 API 產生 PDF，再從瀏覽器列印", Names("PrintDocument PrintDialog PrintPreviewDialog PrintPreviewControl PageSetupDialog"), []),
        new("報表元件", "改用伺服器端產生報表", Names("ReportViewer LocalReport ReportDocument CrystalReportViewer XtraReport ReportPrintTool"), ["CrystalDecisions", "Microsoft.Reporting", "DevExpress.XtraReports", "FastReport", "Stimulsoft"]),
        new(Office, "由 API 用套件產生檔案，伺服器不需要安裝 Office", [], ["Microsoft.Office.Interop"]),
        new("序列埠", "瀏覽器有限制，要評估本機代理程式或 Web Serial", Names("SerialPort"), []),
        new(CardReader, "瀏覽器不能直接使用，要評估本機代理程式", Names("SCardContext SCardReader CardReader SmartCardReader"), ["PCSC"]),
        new(Native, "確認用途；硬體相關的要評估本機代理程式", [], []),
        new(WindowsApi, "確認用途，多半可以不搬", [], []),
        new(ActiveX, "找對應的網頁元件，或改由 API 處理", Names("AxHost"), []),
        new(Process, "瀏覽器不能開啟本機程式，要確認用途", [], []),
        new(WindowsUser, "網頁讀不到，改用公司的登入機制", [], []),
        new(LocalFiles, "網頁碰不到使用者電腦的檔案，要決定改放哪裡", Names("File Directory FileInfo DirectoryInfo FileStream StreamWriter StreamReader"), []),
        new("登錄檔", "改存到資料庫或使用者設定", Names("Registry RegistryKey"), []),
        new("檔案對話框", "改成網頁上傳與下載", Names("OpenFileDialog SaveFileDialog FolderBrowserDialog"), []),
        new("監看資料夾", "移到 API 端的背景工作", Names("FileSystemWatcher"), []),
        new("系統列圖示", "網頁沒有對應功能，評估改用通知", Names("NotifyIcon"), []),
        new("剪貼簿", "瀏覽器可以用，但需要使用者授權", Names("Clipboard"), []),
        new("計時器與背景作業", "判斷要改成定時更新，還是 API 端的背景工作", Names("Timer BackgroundWorker"), []),
        new("網路連線", "移到 API 端", Names("TcpClient TcpListener UdpClient Socket FtpWebRequest SmtpClient"), []),
        new("呼叫其他服務", "移到 API 端，並確認對方是否仍支援", [], ["System.ServiceModel", "System.Web.Services", "System.Runtime.Remoting"]),
        new(ClickOnce, "改成網頁後不需要安裝", Names("ApplicationDeployment"), []),
    ];

    public static readonly HashSet<string> Connections = Names(
        "OracleConnection SqlConnection OleDbConnection OdbcConnection MySqlConnection SQLiteConnection NpgsqlConnection DB2Connection FbConnection");

    public const string Database = "資料庫連線";

    public static string AdviceFor(string category) => Features.FirstOrDefault(f => f.Category == category)?.Advice ?? "";

    public static string NativeCategory(string library)
    {
        var name = Path.GetFileNameWithoutExtension(library.Replace('\\', '/')).ToLowerInvariant();
        if (name.Contains("scard") || name.Contains("card")) return CardReader;
        return name is "user32" or "kernel32" or "gdi32" or "shell32" or "advapi32" or "ole32" or "oleaut32" or "comctl32" or "comdlg32" or "uxtheme"
            or "dwmapi" or "ntdll" or "shlwapi" or "winmm" or "imm32" or "version" or "psapi" or "wininet" or "crypt32" or "msvcrt" or "userenv" or "credui"
            ? WindowsApi : Native;
    }

    private static HashSet<string> Names(string names) => new(names.Split(' '), StringComparer.Ordinal);
}
