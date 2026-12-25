using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LegacyScan;

/// <summary>掃描的主流程：讀檔、合併類別、追呼叫關係，最後整理成 <see cref="ScanResult"/>。</summary>
public static partial class Scanner
{
    [GeneratedRegex(@"^[\p{L}_][\w$#]*(\.[\p{L}_][\w$#]*){0,3}$")]
    private static partial Regex ProcedurePattern();

    [GeneratedRegex(@"^\{\w+\}$")]
    private static partial Regex VariablePattern();

    /// <summary>「儲存(&S)」的快速鍵標記。</summary>
    [GeneratedRegex(@"\(&\w\)|&(?=\w)")]
    private static partial Regex Mnemonic();

    public static ScanResult Scan(string root) => new Session(new SourceTree(root), Path.GetFileName(Path.GetFullPath(root).TrimEnd('/', '\\'))).Run();

    private sealed class Session(SourceTree tree, string name)
    {
        private readonly Dictionary<string, FileFacts> _files = [];
        private readonly Dictionary<MethodFact, List<SqlEntry>> _sql = [];
        private readonly List<string> _big5 = [], _uncertain = [], _syntaxErrors = [], _notCompiled = [];
        private readonly List<SecretFact> _secrets = [];
        private ProjectSet _projects = null!;
        private TypeIndex _index = null!;
        private CallGraph _calls = null!;
        private Dictionary<TypeInfo, (string Kind, bool IsInferred)> _forms = null!;
        private Dictionary<TypeInfo, string> _ids = null!;

        public ScanResult Run()
        {
            _projects = ProjectFiles.Read(tree);
            ReadSources();
            foreach (var config in tree.WithExtension(".config", ".settings", ".ini", ".udl").Select(tree.Read).OfType<SourceFile>())
                _secrets.AddRange(Secrets.InConfig(config));

            _index = new TypeIndex(_files.SelectMany(f => f.Value.Types.Select(t => (_projects.Compiled?.GetValueOrDefault(f.Key) ?? "", t))));
            _forms = _index.Types.Select(t => (Type: t, Form: Classify(t))).Where(x => x.Form is not null).ToDictionary(x => x.Type, x => x.Form!.Value);
            _ids = UniqueNames(_index.Types);
            _calls = new CallGraph(_index, _forms.ContainsKey);
            CollectSql();

            var forms = _forms.Keys.OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => _ids[t], StringComparer.Ordinal).Select(DescribeForm).ToList();
            var sql = _sql.Values.SelectMany(s => s).OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line)
                .Select(s => s with { UsedBy = forms.Where(f => f.Sql.Contains(s.Id)).Select(f => f.Id).ToList() }).ToList();

            return new ScanResult(
                ScanResult.CurrentSchema,
                name,
                new FileSummary(
                    _files.Count, _big5.Count, _uncertain, tree.Unreadable.Distinct().ToList(), _syntaxErrors, _notCompiled, _projects.Failed,
                    tree.WithExtension(".rpt", ".rdlc", ".rdl", ".mrt", ".frx", ".repx").ToList(),
                    tree.WithExtension(".sql", ".prc", ".pkb", ".pks", ".fnc").ToList(),
                    tree.WithExtension(".xls", ".xlsx", ".csv", ".mdb", ".accdb", ".dmp", ".bak", ".pfx").ToList()),
                _projects.Projects,
                WithOpeners(forms),
                sql,
                Tables(sql),
                Features(),
                Startup(),
                _secrets.Distinct().OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line).Select(s => new Location(s.File, s.Line, s.Reason)).ToList());
        }

        // ---- 讀檔 ----

        private void ReadSources()
        {
            var sources = new List<SourceFile>();
            foreach (var path in tree.WithExtension(".cs", ".vb"))
            {
                if (_projects.Compiled is { } compiled && !compiled.ContainsKey(path)) _notCompiled.Add(path);
                else if (tree.Read(path) is { } file) sources.Add(file);
            }

            var parsed = sources.AsParallel().AsOrdered()
                .Select(f => (File: f, Facts: f.Path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) ? VisualBasicReader.Read(f) : CSharpReader.Read(f)));
            foreach (var (file, facts) in parsed)
            {
                _files[file.Path] = facts;
                _secrets.AddRange(facts.Secrets);
                if (file.Encoding == FileEncoding.Big5) _big5.Add(file.Path);
                if (file.Encoding == FileEncoding.Uncertain) _uncertain.Add(file.Path);
                if (facts.SyntaxErrors > 0) _syntaxErrors.Add(file.Path);
            }
        }

        // ---- 表單 ----

        private static (string Kind, bool IsInferred)? Classify(TypeInfo type)
        {
            if (type.Kind != TypeKind.Class) return null;
            var root = TypeIndex.ExternalRoot(type);
            if (root is null || Catalog.NotForms.Contains(root)) return null;
            if (Catalog.FormBases.Contains(root)) return ("Form", false);
            if (Catalog.UserControlBases.Contains(root)) return ("UserControl", false);
            // 基底表單放在公司共用的 DLL 時，只能靠名稱或設計工具產生的方法判斷
            if (root.EndsWith("Form", StringComparison.OrdinalIgnoreCase) || root.EndsWith("Frm", StringComparison.OrdinalIgnoreCase)) return ("Form", true);
            var hasDesigner = type.Lineage().Any(t => t.Methods.Any(m => m.Name == "InitializeComponent"));
            return hasDesigner && !IsKnownControl(root) ? ("Form", true) : null;
        }

        // class MyButton : Button 是自訂控制項，不是畫面
        private static bool IsKnownControl(string root) =>
            Catalog.ButtonTypes.Contains(root) || Catalog.GridTypes.Contains(root)
            || root is "Control" or "TextBox" or "ComboBox" or "Label" or "Panel" or "ListView" or "TreeView" or "RichTextBox" or "PictureBox" or "GroupBox" or "TabControl" or "TabPage" or "ToolStrip" or "CheckBox" or "DateTimePicker" or "NumericUpDown";

        private static Dictionary<TypeInfo, string> UniqueNames(List<TypeInfo> types)
        {
            var ids = new Dictionary<TypeInfo, string>();
            foreach (var sameName in types.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            {
                var isUnique = sameName.Count() == 1;
                var isFullUnique = sameName.Select(t => t.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == sameName.Count();
                foreach (var type in sameName)
                    ids[type] = isUnique ? type.Name : isFullUnique ? type.FullName : $"{Path.GetFileNameWithoutExtension(type.Project)}:{type.FullName}";
            }
            return ids;
        }

        private FormInfo DescribeForm(TypeInfo type)
        {
            var (kind, isInferred) = _forms[type];
            var texts = Texts(type);
            var controls = type.Members.Where(m => m.IsField && IsControl(m, type))
                .Select(m => new ControlInfo(m.Name, TypeIndex.SimpleName(m.Type), texts.GetValueOrDefault(m.Name))).ToList();
            var actions = type.Lineage().SelectMany(t => Actions(type, t, texts)).ToList();
            var everything = type.Lineage().SelectMany(t => t.Methods).Select(m => _calls.From(type, m)).ToList();

            return new FormInfo(
                _ids[type], type.Name, kind,
                texts.GetValueOrDefault("this"),
                type.Main.File, type.Main.Line,
                type.Bases.FirstOrDefault(b => b.Kind == TypeKind.Class)?.Name ?? type.ExternalBases.FirstOrDefault(),
                isInferred,
                controls,
                actions,
                Grids(type, texts).ToList(),
                ButtonsWithoutHandler(type, actions).ToList(),
                Ids(everything.SelectMany(r => r.Opens)),
                [],
                everything.SelectMany(SqlOf).Select(s => s.Id).Distinct().Order(StringComparer.Ordinal).ToList(),
                FeaturesNear(everything).Concat(Features().Where(f => f.Owner == _ids[type]).Select(f => f.Category)).Where(c => c != Catalog.Database)
                    .Distinct().Order(StringComparer.Ordinal).ToList());
        }

        private List<string> Ids(IEnumerable<TypeInfo> types) => types.Distinct().Select(t => _ids[t]).Order(StringComparer.Ordinal).ToList();

        /// <summary>控制項與表單本身（this）的文字，來自程式碼或 .resx。</summary>
        private Dictionary<string, string> Texts(TypeInfo type)
        {
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in type.Lineage())
            {
                foreach (var p in t.Properties.Where(p => p.Name is "Text" or "Caption" or "HeaderText")) AddText(p.Target, p.Value);

                // 有做多國語系的表單，文字放在 .resx
                foreach (var (key, value) in t.Parts.Select(p => p.File).Distinct().SelectMany(ResourcesOf))
                    if (key.EndsWith(".Text", StringComparison.Ordinal) || key.EndsWith(".HeaderText", StringComparison.Ordinal))
                        AddText(key[..key.LastIndexOf('.')] is var target && target == "$this" ? "this" : target, value);
            }

            // 先找到的優先，除了 {…} 這種執行時才知道的文字
            void AddText(string target, string value)
            {
                value = Mnemonic().Replace(value, "").Trim();
                if (value is "" or "\"\"" || texts.TryGetValue(target, out var known) && !known.StartsWith('{')) return;
                texts[target] = Secrets.Mask(value);
            }
            return texts;
        }

        private IEnumerable<(string Key, string Value)> ResourcesOf(string sourceFile)
        {
            var stem = Regex.Replace(sourceFile, @"(\.designer)?\.(cs|vb)$", "", RegexOptions.IgnoreCase);
            var names = new[] { ".resx", ".zh-TW.resx", ".zh-Hant.resx" };
            return tree.Files.Where(f => names.Any(n => f.Equals(stem + n, StringComparison.OrdinalIgnoreCase))).SelectMany(ReadResources);
        }

        private readonly Dictionary<string, List<(string, string)>> _resources = [];

        private List<(string Key, string Value)> ReadResources(string path)
        {
            if (_resources.TryGetValue(path, out var known)) return known;
            var result = new List<(string, string)>();
            try
            {
                if (tree.Read(path) is { } file)
                    foreach (var data in XDocument.Parse(file.Text).Root!.Elements("data").Where(d => d.Attribute("type") is null && d.Attribute("mimetype") is null))
                        if (data.Element("value")?.Value is { } value && value.Trim().Length > 0) result.Add(((string)data.Attribute("name")!, value));
            }
            catch (XmlException) { _syntaxErrors.Add(path); }
            return _resources[path] = result;
        }

        private bool IsControl(MemberFact member, TypeInfo type) =>
            type.Hooks.Any(h => h.Target.Equals(member.Name, type.Comparison))
            || type.Properties.Any(p => p.Target.Equals(member.Name, type.Comparison) && p.Name is "Name" or "Text" or "Location" or "Size" or "HeaderText" or "Caption");

        // ---- 操作 ----

        private IEnumerable<ActionInfo> Actions(TypeInfo form, TypeInfo declaring, Dictionary<string, string> texts)
        {
            foreach (var hook in declaring.Hooks)
            {
                var handlers = _calls.Handlers(hook, form, declaring);
                var isKnownEvent = Catalog.UserEvents.Contains(hook.Event) || Catalog.OtherEvents.Contains(hook.Event);
                // 沒有寫 new EventHandler(...) 的 a.b += c，找不到對應方法時當成一般加法
                if (!hook.IsCertain && handlers.Count == 0 && !isKnownEvent) continue;

                var member = form.Lineage().SelectMany(t => t.Members).FirstOrDefault(m => m.Name.Equals(hook.Target, form.Comparison));
                yield return Describe(form, declaring, hook.Target, member?.Type, hook.Event, Catalog.UserEvents.Contains(hook.Event),
                    hook.Inline?.Name ?? hook.Handler!.Name, handlers, hook.File, hook.Line, texts);
            }
            // protected override void OnLoad(...) 和 ProcessCmdKey 也是事件的一種
            foreach (var method in declaring.Methods.Where(m => m.IsOverride && (m.Name.StartsWith("On", StringComparison.Ordinal) || m.Name == "ProcessCmdKey")))
                yield return Describe(form, declaring, "this", null, method.Name, method.Name == "ProcessCmdKey", method.Name, [method], method.File, method.Line, texts);
        }

        private ActionInfo Describe(TypeInfo form, TypeInfo declaring, string control, string? type, string eventName, bool isUser, string handler,
            List<MethodFact> handlers, string file, int line, Dictionary<string, string> texts)
        {
            var reach = handlers.Select(h => _calls.From(form, h)).ToList();
            return new ActionInfo(
                $"{_ids[form]}.{(control == "this" ? "" : control + ".")}{eventName}",
                control == "this" ? "（表單）" : control,
                type is null ? null : TypeIndex.SimpleName(type),
                control == "this" ? null : texts.GetValueOrDefault(control),
                eventName, isUser, handler, handlers.Count > 0,
                handlers.FirstOrDefault()?.File ?? file, handlers.FirstOrDefault()?.Line ?? line,
                form == declaring ? null : _ids[declaring],
                reach.SelectMany(SqlOf).DistinctBy(s => s.Id).ToList(),
                Ids(reach.SelectMany(r => r.Opens)),
                FeaturesNear(reach).Where(c => c != Catalog.Database).Distinct().Order(StringComparer.Ordinal).ToList(),
                reach.SelectMany(r => r.Methods).Where(v => v.IsNear).SelectMany(v => v.Method.Calls.SelectMany(c => MessagesOf(v.Method, c))).Distinct().ToList(),
                reach.SelectMany(r => r.Unresolved).Where(_databaseMethods.Contains).Distinct().Order(StringComparer.Ordinal).ToList());
        }

        /// <summary>跳出的訊息。先存進變數才顯示的，找出同一個方法裡存進那個變數的每一種內容。</summary>
        private static IEnumerable<string> MessagesOf(MethodFact method, CallFact call)
        {
            if (!Catalog.ShowsMessage(call.Receiver is null ? call.Name : $"{call.Receiver.Names}.{call.Name}")) return [];
            foreach (var (_, text) in call.StringArguments)
            {
                if (!VariablePattern().IsMatch(text)) return [Secrets.Mask(text)];
                var name = text[1..^1];
                var values = method.Strings.Where(s => s.Text.Length > 0 && s.AssignedTo == name).Select(s => Secrets.Mask(s.Text)).ToList();
                // 內容由別的地方傳進來就查不到。其他型別的變數是視窗，例如 MessageBox.Show(this, "…")，要往後找
                if (values.Count > 0 || method.Locals.TryGetValue(name, out var local) && local.Type is "string" or "String" or null) return values;
            }
            return [];
        }

        private IEnumerable<string> ButtonsWithoutHandler(TypeInfo type, List<ActionInfo> actions) =>
            type.Members.Where(m => m.IsField && Catalog.ButtonTypes.Contains(_index.RootTypeName(m.Type, type)))
                .Where(m => !actions.Any(a => a.Control.Equals(m.Name, type.Comparison)))
                // 有設 DialogResult 的按鈕會直接關閉視窗，本來就不需要方法
                .Where(m => !type.Properties.Any(p => p.Target.Equals(m.Name, type.Comparison) && p.Name == "DialogResult" && !p.Value.Contains("None"))
                    && !type.Properties.Any(p => p.Name is "CancelButton" && p.Value.Contains(m.Name, type.Comparison)))
                .Where(m => !HasSubmenu(type, m.Name))
                .Select(m => m.Name);

        // 「檔案」「編輯」這種只用來展開子選單的項目
        private static bool HasSubmenu(TypeInfo type, string item) =>
            type.Properties.Any(p => p.Name == "DropDown" && p.Target.Equals(item, type.Comparison))
            || type.MethodsNamed("InitializeComponent").SelectMany(m => m.Calls)
                .Any(c => c.Receiver?.Parts is [.., var owner, "DropDownItems" or "MenuItems"] && owner.Equals(item, type.Comparison));

        private List<FormInfo> WithOpeners(List<FormInfo> forms)
        {
            var openers = forms.SelectMany(f => f.Opens.Select(o => (Opened: o, By: f.Id))).ToList();
            foreach (var type in _index.Types.Where(t => !_forms.ContainsKey(t)))
                foreach (var method in type.Methods)
                    // 只看直接開啟的，否則每個間接呼叫的類別都會變成開啟者
                    foreach (var call in method.Calls)
                        foreach (var opened in _calls.OpenedBy(call, method)) openers.Add((_ids[opened], $"{_ids[type]}.{method.Name}"));

            foreach (var app in tree.WithExtension(".myapp"))
                if (Regex.Match(tree.Read(app)?.Text ?? "", @"<MainForm>\s*([^<\s]+)") is { Success: true } main) openers.Add((main.Groups[1].Value, "應用程式啟動"));

            var lookup = openers.ToLookup(o => o.Opened, o => o.By);
            return forms.Select(f => f with
            {
                OpenedBy = lookup[f.Id].Distinct().Order(StringComparer.Ordinal).ToList(),
            }).ToList();
        }

        // ---- 表格 ----

        private IEnumerable<GridInfo> Grids(TypeInfo type, Dictionary<string, string> texts)
        {
            var grids = type.Members.Where(m => m.IsField && Catalog.GridTypes.Contains(_index.RootTypeName(m.Type, type))).ToList();
            var columns = type.Members.Where(m => m.IsField && Regex.IsMatch(TypeIndex.SimpleName(m.Type), @"^(DataGridView\w+Column|(Banded)?GridColumn)$")).ToList();

            foreach (var grid in grids)
            {
                var root = _index.RootTypeName(grid.Type, type);
                var properties = type.Properties.Where(p => p.Target.Equals(grid.Name, type.Comparison)).ToList();
                // 一張表單有好幾個表格時，分不出欄位屬於哪一個，就不硬猜
                var own = grids.Count == 1 ? columns : [];
                var evidence = type.Hooks.Where(h => h.Target.Equals(grid.Name, type.Comparison) && Catalog.GridEditEvents.Contains(h.Event)).Select(h => h.Event)
                    .Concat(own.Select(c => TypeIndex.SimpleName(c.Type)).Where(t => t is "DataGridViewComboBoxColumn" or "DataGridViewCheckBoxColumn"))
                    .Distinct().ToList();
                var readOnly = properties.Where(p => p.Name == "ReadOnly").Select(p => p.Value).Distinct().ToList();
                if (readOnly is ["false"]) evidence.Add("ReadOnly = false");

                yield return new GridInfo(
                    grid.Name, TypeIndex.SimpleName(grid.Type),
                    Editing(),
                    evidence,
                    own.Count(c => type.Properties.Any(p => p.Target.Equals(c.Name, type.Comparison) && p is { Name: "Frozen", Value: "true" })),
                    properties.Any(p => p is { Name: "VirtualMode", Value: "true" }),
                    own.Select(c => texts.GetValueOrDefault(c.Name) ?? c.Name).ToList());

                string Editing()
                {
                    if (readOnly is ["true"] || properties.Any(p => p.Name == "EditMode" && p.Value.Contains("EditProgrammatically"))) return GridEditing.ReadOnly;
                    if (readOnly.Any(v => v != "false")) return GridEditing.Switches;
                    if (evidence.Count > 0) return GridEditing.Editable;
                    return root == "DataGridView" ? GridEditing.NotLocked : GridEditing.Unknown;
                }
            }
        }

        // ---- SQL ----

        /// <summary>名稱對得上「會用到資料庫的方法」時，才把無法判斷的呼叫列出來，否則雜訊太多。</summary>
        private HashSet<string> _databaseMethods = [];

        /// <summary>程式一啟動就執行的，例如讀取使用者的權限。不屬於任何畫面，但常常影響所有畫面。</summary>
        private List<SqlLink> Startup() =>
            _index.Types.Where(t => !_forms.ContainsKey(t))
                .SelectMany(t => t.Methods.Where(m => m.IsCallable && (m.Name.Equals("Main", t.Comparison) || t.Name == "MyApplication" && m.Name.EndsWith("_Startup", StringComparison.OrdinalIgnoreCase))).Select(m => _calls.From(t, m)))
                .SelectMany(SqlOf).DistinctBy(s => s.Id).ToList();

        private IEnumerable<SqlLink> SqlOf(CallGraph.Reach reach) =>
            reach.Methods.Where(v => _sql.ContainsKey(v.Method)).SelectMany(v => _sql[v.Method].Select(s => new SqlLink(s.Id, string.Join(" → ", v.Path))))
                .Concat(reach.Adapters.SelectMany(a => a.Adapter.Methods.SelectMany(m => _sql.GetValueOrDefault(m) ?? [])
                    .Where(s => s.Verb == "PROCEDURE" || (s.Verb == "SELECT") == a.Reads).Select(s => new SqlLink(s.Id, string.Join(" → ", a.Path)))));

        private void CollectSql()
        {
            var wrappers = new Dictionary<MethodFact, int>();
            foreach (var type in _index.Types)
            {
                foreach (var method in type.Methods)
                {
                    foreach (var site in method.Strings)
                    {
                        if (SqlText.Analyze(site.Text) is { } info) Add(type, method, info.Verb, site.Text, site.Line, site.IsDynamic, site.IsConditional, info);
                        else if (SqlText.IsScriptPath(site.Text)) AddScript(type, method, site);
                    }

                    foreach (var procedure in method.ProcedureNames)
                    {
                        var text = procedure.Text ?? method.Strings.LastOrDefault(s => s.AssignedTo == procedure.Expression && !s.IsDynamic)?.Text;
                        var parameter = text is null ? method.Parameters.FindIndex(p => p.Equals(procedure.Expression, type.Comparison)) : -1;
                        if (parameter >= 0) wrappers[method] = parameter;
                        else if (text is null) AddProcedure(type, method, FlatText.Unknown(procedure.Expression).Text, procedure.Line);
                        else if (ProcedurePattern().IsMatch(text.Trim())) AddProcedure(type, method, SqlText.Normalize(text.Trim()), procedure.Line);
                    }
                }
            }

            // DbHelper.RunProcedure("PKG.SAVE", …) 這種共用函式，名稱要從呼叫的地方找
            foreach (var type in wrappers.Count == 0 ? [] : _index.Types)
                foreach (var method in type.Methods)
                    foreach (var call in method.Calls.Where(c => c.Arguments.Length > 0))
                        foreach (var target in _calls.DirectTargets(call, method).Distinct())
                            if (wrappers.TryGetValue(target, out var index) && call.StringArguments.FirstOrDefault(a => a.Index == index).Text is { } text && ProcedurePattern().IsMatch(text))
                                AddProcedure(type, method, SqlText.Normalize(text), method.Strings.FirstOrDefault(s => s.Text == text)?.Line ?? method.Line);

            // 放在 Resources.resx 的 SQL，掛到自動產生的 Resources.QueryOrder 屬性上
            foreach (var type in _index.Types.Where(t => !_forms.ContainsKey(t) && t.Main.File.Contains(".designer.", StringComparison.OrdinalIgnoreCase)))
                foreach (var (key, value) in ResourcesOf(type.Main.File))
                    if (SqlText.Analyze(value) is { } info && type.Methods.FirstOrDefault(m => m.Name == key) is { } property)
                        Add(type, property, info.Verb, value, property.Line, false, false, info);

            _databaseMethods = _calls.CallersOf(_sql.Keys).Where(m => m.IsCallable).Select(m => m.Name).ToHashSet();
        }

        private void AddProcedure(TypeInfo type, MethodFact method, string procedure, int line)
        {
            if (_sql.GetValueOrDefault(method)?.Any(s => s.Verb == "PROCEDURE" && s.Text == procedure) != true)
                Add(type, method, "PROCEDURE", procedure, line, procedure.Contains('{'), false, new SqlInfo("PROCEDURE", [], [], [procedure]));
        }

        /// <summary>File.ReadAllText("Schema.sql") 之後執行。內容不在程式碼裡，漏掉的話會看不到它刪了哪些資料表。</summary>
        private void AddScript(TypeInfo type, MethodFact method, StringSite site)
        {
            var name = site.Text.Trim().Replace('\\', '/');
            var file = tree.Files.FirstOrDefault(f => f.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase) || f.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? (tree.Files.Where(f => Path.GetFileName(f).Equals(Path.GetFileName(name), StringComparison.OrdinalIgnoreCase)).ToList() is [var only] ? only : null);
            var info = file is not null && tree.Read(file) is { } content ? SqlText.AnalyzeScript(content.Text) : new SqlInfo(SqlText.Script, [], [], []);
            Add(type, method, SqlText.Script, file ?? site.Text, site.Line, site.IsDynamic, site.IsConditional, info);
        }

        private void Add(TypeInfo type, MethodFact method, string verb, string text, int line, bool isDynamic, bool isConditional, SqlInfo info)
        {
            if (!_sql.TryGetValue(method, out var entries)) _sql[method] = entries = [];
            var owner = $"{_ids[type]}.{method.Name}";
            // 多載的方法名稱相同，編號要接續，才不會重複
            var number = type.Methods.Where(m => m.Name == method.Name).Sum(m => _sql.GetValueOrDefault(m)?.Count ?? 0) + 1;
            entries.Add(new SqlEntry($"{owner}#{number}", verb, Secrets.Mask(text.Trim()), owner, method.File, line, isDynamic, isConditional, info.Reads, info.Writes, info.Procedures, []));
        }

        private static List<TableUse> Tables(List<SqlEntry> sql) =>
            sql.SelectMany(s => s.Reads.Concat(s.Writes)).Distinct().Order(StringComparer.Ordinal)
                .Select(t => new TableUse(t, Users(sql.Where(s => s.Reads.Contains(t))), Users(sql.Where(s => s.Writes.Contains(t))))).ToList();

        private static List<string> Users(IEnumerable<SqlEntry> sql) =>
            sql.SelectMany(s => s.UsedBy.Count > 0 ? s.UsedBy : [s.Owner]).Distinct().Order(StringComparer.Ordinal).ToList();

        // ---- 桌面專屬功能 ----

        private List<FeatureUse>? _features;
        private ILookup<string, FeatureUse>? _featuresByFile;

        /// <summary>這些方法附近用到的功能，例如按鈕透過 CardReader 類別讀卡片。</summary>
        private IEnumerable<string> FeaturesNear(IEnumerable<CallGraph.Reach> reach)
        {
            _featuresByFile ??= Features().ToLookup(f => f.File);
            return reach.SelectMany(r => r.Methods).Where(v => v.IsNear).Select(v => v.Method).Distinct()
                .SelectMany(m => _featuresByFile[m.File].Where(f => f.Line >= m.Line && f.Line <= m.EndLine)).Select(f => f.Category);
        }

        private List<FeatureUse> Features() => _features ??= FindFeatures().Distinct()
            .OrderBy(f => f.Category, StringComparer.Ordinal).ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ToList();

        private IEnumerable<FeatureUse> FindFeatures()
        {
            foreach (var project in _projects.Projects)
            {
                if (project.ClickOnce) yield return new FeatureUse(Catalog.ClickOnce, "專案有發佈設定", null, project.File, 1);
                foreach (var com in project.ComReferences.Where(c => c is not ("stdole" or "VBIDE")))
                    yield return new FeatureUse(com.Contains("Office", StringComparison.OrdinalIgnoreCase) || com is "Excel" or "Word" ? Catalog.Office : Catalog.ActiveX, com, null, project.File, 1);
            }

            foreach (var (path, facts) in _files)
            {
                foreach (var import in facts.Imports)
                    foreach (var feature in Catalog.Features.Where(f => f.Namespaces.Any(n => import.Type.StartsWith(n, StringComparison.OrdinalIgnoreCase))))
                        yield return new FeatureUse(feature.Category, import.Type, facts.Types.Count == 1 ? OwnerId(facts.Types[0]) : null, path, import.Line);
            }

            foreach (var type in _index.Types)
                foreach (var part in type.Parts)
                {
                    foreach (var native in part.NativeCalls)
                        yield return new FeatureUse(Catalog.NativeCategory(native.Library), native.Library, _ids[type], part.File, native.Line);
                    foreach (var use in part.Uses)
                        if (FeatureOf(use, type) is { } category)
                            yield return new FeatureUse(category, use.Member is null || category != Catalog.Office ? TypeIndex.SimpleName(use.Type) : use.Member, _ids[type], part.File, use.Line);
                }
        }

        private string? OwnerId(TypePart part) => _index.Types.FirstOrDefault(t => t.Parts.Contains(part)) is { } type ? _ids[type] : null;

        private string? FeatureOf(TypeUse use, TypeInfo type)
        {
            var simple = TypeIndex.SimpleName(use.Type);
            if (simple == "CreateObject") return use.Member is { } id && Regex.IsMatch(id, "^(Excel|Word|Outlook|PowerPoint)\\.") ? Catalog.Office : Catalog.ActiveX;
            if (_index.Resolve(use.Type, type).Count > 0) return null;
            if (simple == "Process" && use.Member == "Start") return Catalog.Process;
            if (simple == "Environment" && use.Member is "UserName" or "UserDomainName" || simple == "WindowsIdentity" && use.Member == "GetCurrent") return Catalog.WindowsUser;
            if (simple is "Image" or "Bitmap" or "Icon" && use.Member == "FromFile") return Catalog.LocalFiles;
            if (Catalog.Connections.Contains(simple)) return Catalog.Database;
            if (use.Member is null && Regex.IsMatch(use.Type, @"^(Ax[A-Z]\w*Lib\.|AxInterop\.)?Ax[A-Z]\w+$")) return Catalog.ActiveX;
            return Catalog.Features.FirstOrDefault(f => f.Types.Contains(simple))?.Category;
        }
    }
}

/// <summary>表格能不能在格子裡直接編輯，決定前端需要哪種表格元件。</summary>
public static class GridEditing
{
    public const string ReadOnly = "唯讀";
    public const string Editable = "有編輯";
    public const string Switches = "依情況切換";
    /// <summary>DataGridView 預設可以編輯，但很多人只是忘了關掉，所以要人工確認。</summary>
    public const string NotLocked = "沒設唯讀";
    public const string Unknown = "無法判斷";
}
