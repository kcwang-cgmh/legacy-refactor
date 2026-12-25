namespace LegacyScan;

/// <summary>從一個方法開始，追出它會執行到哪些方法、開啟哪些畫面。</summary>
internal sealed class CallGraph
{
    /// <param name="Path">從起點走到這裡經過的方法，最短的一條。</param>
    /// <param name="IsNear">在 <see cref="NearDepth"/> 層以內。</param>
    public sealed record Visit(MethodFact Method, bool IsNear, IReadOnlyList<string> Path);

    public sealed record AdapterCall(TypeInfo Adapter, bool Reads, IReadOnlyList<string> Path);

    /// <summary>依照距離排序，近的在前面。</summary>
    public sealed record Reach(IReadOnlyList<Visit> Methods, IReadOnlyList<AdapterCall> Adapters, IReadOnlySet<TypeInfo> Opens, IReadOnlySet<string> Unresolved);

    private readonly record struct Step(TypeInfo Self, MethodFact Method);

    /// <summary>
    /// 隔太多層才開啟的畫面或用到的功能，多半屬於共用元件，全部列出來反而看不出重點。SQL 不受這個限制。
    /// </summary>
    private const int NearDepth = 5;

    /// <summary>一個方法直接連到的東西。</summary>
    private sealed record Links(List<Step> Next, List<TypeInfo> Opens, List<string> Unresolved, List<(TypeInfo Adapter, string Method)> Adapters);

    private readonly TypeIndex _index;
    private readonly Func<TypeInfo, bool> _isForm;
    private readonly Dictionary<MethodFact, TypeInfo> _owners;
    private readonly ILookup<string, (TypeInfo Module, MethodFact Method)> _moduleMethods;
    private readonly Dictionary<Step, Links> _links = [];
    private readonly Dictionary<Step, Reach> _reaches = [];

    public CallGraph(TypeIndex index, Func<TypeInfo, bool> isForm)
    {
        _index = index;
        _isForm = isForm;
        _owners = index.Types.SelectMany(t => t.Methods.Select(m => (t, m))).ToDictionary(x => x.m, x => x.t);
        _moduleMethods = index.Types.Where(t => t.Kind == TypeKind.Module).SelectMany(t => t.Methods.Select(m => (t, m)))
            .ToLookup(x => x.m.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="self">實際執行時的類別。基底表單呼叫的 DoSave() 要對到子表單覆寫的版本。</param>
    public Reach From(TypeInfo self, MethodFact start)
    {
        if (_reaches.TryGetValue(new Step(self, start), out var known)) return known;

        var origin = new Step(self, start);
        var cameFrom = new Dictionary<Step, (Step? From, int Depth)> { [origin] = (null, 1) };
        var methods = new Dictionary<MethodFact, Visit>();
        var adapters = new Dictionary<(TypeInfo, bool), AdapterCall>();
        var opens = new HashSet<TypeInfo>();
        var unresolved = new HashSet<string>();
        var queue = new Queue<Step>([origin]);
        while (queue.TryDequeue(out var step))
        {
            var depth = cameFrom[step].Depth;
            methods.TryAdd(step.Method, new Visit(step.Method, depth <= NearDepth, new LazyPath(() => PathTo(step, cameFrom))));
            var links = LinksOf(step);
            if (depth <= NearDepth) opens.UnionWith(links.Opens);
            unresolved.UnionWith(links.Unresolved);
            foreach (var (adapter, method) in links.Adapters)
                adapters.TryAdd((adapter, IsReadMethod(method)), new AdapterCall(adapter, IsReadMethod(method), new LazyPath(() => [.. PathTo(step, cameFrom), $"{adapter.Name}.{method}"])));
            foreach (var next in links.Next)
                if (cameFrom.TryAdd(next, (step, depth + 1))) queue.Enqueue(next);
        }
        opens.Remove(self);
        return _reaches[origin] = new Reach([.. methods.Values], [.. adapters.Values], opens, unresolved);
    }

    private List<string> PathTo(Step end, Dictionary<Step, (Step? From, int Depth)> cameFrom)
    {
        var path = new List<string>();
        for (Step? step = end; step is { } s; step = cameFrom[s].From) path.Insert(0, $"{_owners[s.Method].Name}.{s.Method.Name}");
        return path;
    }

    /// <summary>大部分的路徑不會用到，真的要輸出時才組字串。</summary>
    private sealed class LazyPath(Func<List<string>> build) : IReadOnlyList<string>
    {
        private List<string>? _path;
        private List<string> Path => _path ??= build();
        public string this[int index] => Path[index];
        public int Count => Path.Count;
        public IEnumerator<string> GetEnumerator() => Path.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => Path.GetEnumerator();
    }

    /// <summary>直接或間接會執行到 targets 的所有方法。</summary>
    public HashSet<MethodFact> CallersOf(IEnumerable<MethodFact> targets)
    {
        var callers = _owners.SelectMany(o => LinksOf(new Step(o.Value, o.Key)) is var links
                ? links.Next.Select(n => n.Method).Concat(links.Adapters.SelectMany(a => a.Adapter.Methods)).Distinct().Select(m => (Target: m, Caller: o.Key)) : [])
            .ToLookup(x => x.Target, x => x.Caller);
        var result = new HashSet<MethodFact>();
        var queue = new Queue<MethodFact>(targets);
        while (queue.TryDequeue(out var method))
            if (result.Add(method))
                foreach (var caller in callers[method]) queue.Enqueue(caller);
        return result;
    }

    private Links LinksOf(Step step)
    {
        if (_links.TryGetValue(step, out var known)) return known;
        var links = new Links([], [], [], []);
        foreach (var call in step.Method.Calls)
        {
            if (IsOpening(call)) links.Opens.AddRange(Receivers(call, step, out _).Where(_isForm));

            var targets = Targets(call, step, out var isUnknown);
            foreach (var next in targets)
            {
                // 建立另一個畫面只記錄「會開啟」，不把那個畫面的內容算進來
                if (call.Name == "建構子" && _isForm(next.Self)) continue;
                if (IsTableAdapter(next.Self) && next.Self != step.Self) links.Adapters.Add((next.Self, call.Name));
                else links.Next.Add(next);
            }
            if (isUnknown) links.Unresolved.Add(call.Name);
        }
        return _links[step] = links;
    }

    public static bool IsOpening(CallFact call) => call.Name == "建構子" || call.Name.ToUpperInvariant() is "SHOW" or "SHOWDIALOG";

    /// <summary>事件處理方法，可能有好幾個多載或覆寫。</summary>
    public List<MethodFact> Handlers(HookFact hook, TypeInfo self, TypeInfo declaring)
    {
        if (hook.Inline is { } inline) return [inline];
        var origin = new MethodFact { Name = "", File = hook.File, Line = hook.Line, EndLine = hook.Line };
        return Targets(hook.Handler!, new Step(self, origin), out _, declaring).Select(s => s.Method).Where(m => m.IsCallable).Distinct().ToList();
    }

    /// <summary>直接呼叫到的方法，用來找出包裝 Stored Procedure 的共用函式。</summary>
    public IEnumerable<MethodFact> DirectTargets(CallFact call, MethodFact caller) =>
        Targets(call, new Step(_owners[caller], caller), out _).Select(s => s.Method);

    /// <summary>這個呼叫直接開啟的畫面，例如 new OrderForm() 或 OrderForm.Show()。</summary>
    public IEnumerable<TypeInfo> OpenedBy(CallFact call, MethodFact caller) =>
        !IsOpening(call) ? [] : Receivers(call, new Step(_owners[caller], caller), out _).Where(_isForm);

    private List<Step> Targets(CallFact call, Step from, out bool isUnknown, TypeInfo? declaring = null)
    {
        isUnknown = call.IsUnknown;
        if (call.IsUnknown) return [];

        var result = new List<Step>();
        if (call.Receiver is null || call.Receiver is { RootType: null, Names: "this" })
        {
            result.AddRange(Find(from.Self, from.Self, call.Name));
            if (result.Count == 0 && call.Receiver is null)
                result.AddRange(_moduleMethods[call.Name].Select(m => new Step(m.Module, m.Method)));
        }
        else if (call.Receiver is { RootType: null, Names: "base" })
        {
            var owner = declaring ?? _owners.GetValueOrDefault(from.Method, from.Self);
            result.AddRange(owner.Bases.SelectMany(b => Find(b, from.Self, call.Name)));
        }
        else
        {
            foreach (var type in Receivers(call, from, out isUnknown))
            {
                result.AddRange(Find(type, type, call.Name));
                // 變數宣告成介面或基底類別時，實際執行的可能是任何一個實作
                result.AddRange(type.Descendants().SelectMany(d => d.MethodsNamed(call.Name)
                    .Where(m => m.IsOverride || type.Kind == TypeKind.Interface || type.IsAbstract)
                    .Select(m => new Step(d, m))));
            }
            result.AddRange(Raised(call, from));
        }
        return result;
    }

    /// <summary>worker.RunWorkerAsync() 實際執行的是 worker.DoWork 事件。</summary>
    private IEnumerable<Step> Raised(CallFact call, Step from)
    {
        if (!Catalog.RaisesEvents.TryGetValue(call.Name, out var events)) return [];
        var target = call.Receiver!.Parts is ["this", .. var rest] ? string.Join('.', rest) : call.Receiver.Names;
        return from.Self.Lineage().SelectMany(t => t.Hooks.Select(h => (Type: t, Hook: h)))
            .Where(x => events.Contains(x.Hook.Event) && x.Hook.Target.Equals(target, x.Type.Comparison))
            .SelectMany(x => Handlers(x.Hook, from.Self, x.Type)).Select(m => new Step(from.Self, m));
    }

    /// <summary>從 type 開始往上找，第一個有這個方法的類別就是答案。</summary>
    private static IEnumerable<Step> Find(TypeInfo type, TypeInfo self, string name)
    {
        foreach (var candidate in type.Lineage())
        {
            var methods = candidate.MethodsNamed(name).ToList();
            if (methods.Count > 0) return methods.Select(m => new Step(self, m));
            if (name == "建構子") return [];
        }
        return [];
    }

    private List<TypeInfo> Receivers(CallFact call, Step from, out bool isUnknown)
    {
        isUnknown = false;
        return call.Receiver is null or { RootType: null, Names: "this" or "base" } ? [] : TypeOf(call.Receiver, from, 0, out isUnknown);
    }

    /// <summary>判斷 this.service.Orders 這種路徑最後是哪個類別。</summary>
    /// <param name="isUnknown">true 是無法判斷；false 且沒有結果，代表確定是外部元件。</param>
    private List<TypeInfo> TypeOf(MemberPath path, Step from, int depth, out bool isUnknown)
    {
        isUnknown = false;
        var parts = path.Parts;
        var next = 0;
        List<TypeInfo> current;

        if (path.RootType is not null)
        {
            current = _index.Resolve(path.RootType, from.Self);
        }
        else if (parts[0] == "this")
        {
            current = [from.Self];
            next = 1;
        }
        else if (parts[0] == "base")
        {
            current = _owners.GetValueOrDefault(from.Method, from.Self).Bases;
            next = 1;
        }
        else if (from.Method.Locals.TryGetValue(parts[0], out var local))
        {
            next = 1;
            if (local.Type is not null) current = _index.Resolve(local.Type, from.Self);
            else if (local.From is not null && depth < 8) current = TypeOf(local.From, from, depth + 1, out isUnknown);
            else { isUnknown = true; return []; }
        }
        else if (from.Self.MemberType(parts[0]) is { } member)
        {
            current = _index.Resolve(member, from.Self);
            next = 1;
        }
        else
        {
            // 靜態類別，可能帶命名空間：OrderDao、DAL.OrderDao
            current = [];
            for (next = 1; next <= parts.Length && current.Count == 0; next++)
                current = _index.Resolve(string.Join('.', parts[..next]), from.Self);
            next--;
        }

        for (; next < parts.Length && current.Count > 0; next++)
        {
            var types = current.Select(t => (Owner: t, Type: t.MemberType(parts[next]))).ToList();
            if (types.All(t => t.Type is null)) { isUnknown = true; return []; }
            current = types.Where(t => t.Type is not null).SelectMany(t => _index.Resolve(t.Type!, t.Owner)).Distinct().ToList();
        }
        return current;
    }

    // 具型別 DataSet 的 TableAdapter 由設計工具產生，讀取和寫入的 SQL 放在一起，要靠方法名稱分辨
    public static bool IsTableAdapter(TypeInfo type) =>
        type.Name.EndsWith("TableAdapter", StringComparison.OrdinalIgnoreCase) && type.Main.File.Contains(".designer.", StringComparison.OrdinalIgnoreCase);

    private static bool IsReadMethod(string name) =>
        name.StartsWith("Fill", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Get", StringComparison.OrdinalIgnoreCase);
}
