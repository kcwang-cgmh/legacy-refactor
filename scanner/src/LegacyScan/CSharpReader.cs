using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LegacyScan;

/// <summary>把一個 C# 檔案轉成事實。只看語法，所以缺少元件、編譯不過的專案也能掃。</summary>
internal static class CSharpReader
{
    public static FileFacts Read(SourceFile file)
    {
        var root = Parse(file.Text, out var errors);
        var facts = new FileFacts { SyntaxErrors = errors };

        foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
            if (directive.Name is { } name) facts.Imports.Add(new TypeUse(name.ToString(), null, Line(directive)));

        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            facts.Types.Add(new TypeReader(file, facts).Read(type));

        return facts;
    }

    // 舊專案多半是 C# 7.3 以前的寫法，先用舊版解析，避免 field、record 這類新關鍵字誤判
    private static SyntaxNode Parse(string text, out int errors)
    {
        SyntaxNode? best = null;
        errors = int.MaxValue;
        foreach (var version in new[] { LanguageVersion.CSharp7_3, LanguageVersion.Latest })
        {
            var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(version));
            var count = tree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
            if (count < errors) (best, errors) = (tree.GetRoot(), count);
            if (errors == 0) break;
        }
        return best!;
    }

    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static int EndLine(SyntaxNode node) => node.GetLocation().GetLineSpan().EndLinePosition.Line + 1;

    private sealed class TypeReader(SourceFile file, FileFacts facts)
    {
        private TypePart _part = null!;

        public TypePart Read(TypeDeclarationSyntax type)
        {
            _part = new TypePart
            {
                Name = type.Identifier.Text,
                Container = string.Join('.', type.Ancestors().Reverse().Select(a => a switch
                {
                    BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
                    TypeDeclarationSyntax outer => outer.Identifier.Text,
                    _ => "",
                }).Where(n => n.Length > 0)),
                Kind = type is InterfaceDeclarationSyntax ? TypeKind.Interface : TypeKind.Class,
                File = file.Path,
                Line = Line(type),
                IsVisualBasic = false,
                IsAbstract = type.Modifiers.Any(SyntaxKind.AbstractKeyword),
            };
            if (type.BaseList is { } bases) _part.Bases.AddRange(bases.Types.Select(b => b.Type.ToString()));

            foreach (var member in type.Members) ReadMember(member);
            ReadUses(type);
            return _part;
        }

        private void ReadMember(MemberDeclarationSyntax member)
        {
            switch (member)
            {
                case MethodDeclarationSyntax m:
                    AddMember(m.Identifier.Text, m.ReturnType, m, false);
                    ReadBody(m.Identifier.Text, m, m.ParameterList, m.Modifiers.Any(SyntaxKind.OverrideKeyword), (SyntaxNode?)m.Body ?? m.ExpressionBody);
                    foreach (var attribute in m.AttributeLists.SelectMany(l => l.Attributes))
                        if (attribute.Name.ToString().Split('.')[^1] is "DllImport" or "DllImportAttribute"
                            && attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is { } library)
                            _part.NativeCalls.Add(new NativeCall(library.ToString().Trim('@', '"'), Line(m)));
                    break;
                case ConstructorDeclarationSyntax c:
                    ReadBody("建構子", c, c.ParameterList, false, (SyntaxNode?)c.Body ?? c.ExpressionBody);
                    break;
                case PropertyDeclarationSyntax p:
                    AddMember(p.Identifier.Text, p.Type, p, false);
                    ReadBody(p.Identifier.Text, p, null, p.Modifiers.Any(SyntaxKind.OverrideKeyword), p.AccessorList, p.ExpressionBody, p.Initializer);
                    break;
                case BasePropertyDeclarationSyntax p:
                    ReadBody("索引子或事件", p, null, false, p.AccessorList);
                    break;
                case FieldDeclarationSyntax f:
                    foreach (var variable in f.Declaration.Variables)
                    {
                        AddMember(variable.Identifier.Text, f.Declaration.Type, variable, true);
                        if (variable.Initializer is not null) ReadBody(variable.Identifier.Text, variable, null, false, variable);
                    }
                    break;
                case BaseMethodDeclarationSyntax m:
                    ReadBody("運算子", m, m.ParameterList, false, (SyntaxNode?)m.Body ?? m.ExpressionBody);
                    break;
            }
        }

        private void AddMember(string name, TypeSyntax type, SyntaxNode node, bool isField) =>
            _part.Members.Add(new MemberFact(name, type.ToString(), Line(node), isField));

        private MethodFact ReadBody(string name, SyntaxNode node, ParameterListSyntax? parameters, bool isOverride, params SyntaxNode?[] bodies)
        {
            var method = new MethodFact { Name = name, File = file.Path, Line = Line(node), EndLine = EndLine(node), IsOverride = isOverride, IsCallable = node is MethodDeclarationSyntax };
            foreach (var p in parameters?.Parameters ?? [])
            {
                method.Parameters.Add(p.Identifier.Text);
                method.Locals[p.Identifier.Text] = new LocalFact(p.Type?.ToString(), null);
            }
            foreach (var body in bodies.OfType<SyntaxNode>()) new BodyReader(this, method).Read(body);
            _part.Methods.Add(method);
            return method;
        }

        /// <summary>事件直接接匿名方法時，當成一個獨立的方法，才能對應到是哪個按鈕。</summary>
        public MethodFact ReadInline(AnonymousFunctionExpressionSyntax lambda, MethodFact outer)
        {
            var method = new MethodFact
            {
                Name = $"匿名方法（第 {Line(lambda)} 行）",
                File = file.Path,
                Line = Line(lambda),
                EndLine = EndLine(lambda),
                Locals = new Dictionary<string, LocalFact>(outer.Locals),
            };
            new BodyReader(this, method).Read(lambda.Body);
            _part.Methods.Add(method);
            return method;
        }

        public void AddHook(HookFact hook) => _part.Hooks.Add(hook);

        public void AddProperty(PropertyFact property) => _part.Properties.Add(property);

        public void AddSecret(int line, string reason) => facts.Secrets.Add(new SecretFact(file.Path, line, reason));

        public string Path => file.Path;

        private void ReadUses(TypeDeclarationSyntax type)
        {
            foreach (var node in type.DescendantNodes(n => n == type || n is not TypeDeclarationSyntax))
            {
                if (node is MemberAccessExpressionSyntax { Expression: var target } access && IsDottedName(target))
                    _part.Uses.Add(new TypeUse(target.ToString(), access.Name.Identifier.Text, Line(access)));
                else if (node is TypeSyntax name and not PredefinedTypeSyntax && name.Parent is not TypeSyntax && SyntaxFacts.IsInTypeOnlyContext(name))
                    _part.Uses.Add(new TypeUse(name.ToString(), null, Line(name)));
                else if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetTypeFromProgID" } } call)
                    _part.Uses.Add(new TypeUse("CreateObject", call.ArgumentList.Arguments.FirstOrDefault()?.ToString().Trim('"'), Line(call)));
            }
        }

        private static bool IsDottedName(ExpressionSyntax e) =>
            e is IdentifierNameSyntax || e is MemberAccessExpressionSyntax m && IsDottedName(m.Expression);
    }

    private sealed class BodyReader(TypeReader owner, MethodFact method)
    {
        private readonly StringTracker _strings = new(method.Strings, StringComparer.Ordinal);
        private readonly HashSet<SyntaxNode> _handlers = [];
        private bool _usesProcedure;

        public void Read(SyntaxNode body)
        {
            var hooks = body.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.AddAssignmentExpression)).ToList();
            foreach (var declarator in body.DescendantNodesAndSelf().OfType<VariableDeclaratorSyntax>()) ReadLocal(declarator);
            foreach (var loop in body.DescendantNodes().OfType<ForEachStatementSyntax>())
                method.Locals[loop.Identifier.Text] = new LocalFact(loop.Type.IsVar ? null : loop.Type.ToString(), null);
            foreach (var hook in hooks) if (!IsInsideHandler(hook)) ReadHook(hook);

            _usesProcedure = body.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => m.ToString().EndsWith("CommandType.StoredProcedure", StringComparison.Ordinal));

            foreach (var node in body.DescendantNodesAndSelf(n => !_handlers.Contains(n)))
            {
                if (_handlers.Contains(node)) continue;
                ReadCall(node);
                ReadProperty(node);
            }
            Visit(body);
            _strings.FinishAll();
        }

        private bool IsInsideHandler(SyntaxNode node) => node.Ancestors().Any(_handlers.Contains);

        private void ReadLocal(VariableDeclaratorSyntax declarator)
        {
            if (declarator.Parent is not VariableDeclarationSyntax { Parent: not BaseFieldDeclarationSyntax } declaration) return;
            method.Locals[declarator.Identifier.Text] = declaration.Type.IsVar
                ? new LocalFact(null, declarator.Initializer is { } init ? PathOf(init.Value) : null)
                : new LocalFact(declaration.Type.ToString(), null);
        }

        // ---- 事件 ----

        private void ReadHook(AssignmentExpressionSyntax assignment)
        {
            var (target, name) = assignment.Left switch
            {
                MemberAccessExpressionSyntax m => (Strip(m.Expression.ToString()), m.Name.Identifier.Text),
                IdentifierNameSyntax id => ("this", id.Identifier.Text),
                _ => ("", ""),
            };
            if (name == "") return;

            var handler = Unwrap(assignment.Right);
            var isDelegate = false;
            if (handler is ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var only], Initializer: null })
            {
                handler = Unwrap(only.Expression);
                isDelegate = true;
            }

            switch (handler)
            {
                case AnonymousFunctionExpressionSyntax lambda:
                    _handlers.Add(lambda);
                    owner.AddHook(new HookFact(target, name, null, owner.ReadInline(lambda, method), owner.Path, Line(assignment), true));
                    break;
                case IdentifierNameSyntax or MemberAccessExpressionSyntax when CallOf(handler, "") is { } call
                    && (isDelegate || call.Receiver is not null || !method.Locals.ContainsKey(call.Name)):
                    if (isDelegate) _handlers.Add(assignment.Right);
                    owner.AddHook(new HookFact(target, name, call, null, owner.Path, Line(assignment), isDelegate));
                    break;
            }
        }

        // ---- 呼叫與屬性 ----

        private void ReadCall(SyntaxNode node)
        {
            switch (node)
            {
                case InvocationExpressionSyntax invocation:
                    if (CallOf(invocation.Expression, PackStrings(invocation.ArgumentList, Catalog.ShowsMessage(invocation.Expression.ToString()))) is { } call) method.Calls.Add(call);
                    ReadProcedureArgument(invocation);
                    break;
                case ObjectCreationExpressionSyntax creation:
                    method.Calls.Add(new CallFact(new MemberPath(creation.Type.ToString(), ""), "建構子", false, PackStrings(creation.ArgumentList)));
                    if (_usesProcedure && creation.Type.ToString().EndsWith("Command", StringComparison.Ordinal)
                        && creation.ArgumentList?.Arguments.FirstOrDefault() is { } first) AddProcedure(first.Expression);
                    break;
                case MemberAccessExpressionSyntax { Parent: not InvocationExpressionSyntax } or IdentifierNameSyntax { Parent: not (MemberAccessExpressionSyntax or InvocationExpressionSyntax) }:
                    if (!SyntaxFacts.IsInTypeOnlyContext((ExpressionSyntax)node) && CallOf((ExpressionSyntax)node, "") is { } read
                        && !(read.Receiver is null && method.Locals.ContainsKey(read.Name))) method.Calls.Add(read);
                    break;
            }
        }

        /// <param name="keepsFirst">MessageBox.Show(message, "確認") 的第一個引數是變數也要記下來，才不會把標題當成訊息。</param>
        private static string PackStrings(ArgumentListSyntax? arguments, bool keepsFirst = false) =>
            CallFact.PackArguments((arguments?.Arguments ?? []).Select((a, i) => (i, Flatten(a.Expression)))
                .Where(a => a.Item2.HasText || keepsFirst && a.i == 0).Select(a => (a.i, a.Item2.Text)));

        private static CallFact? CallOf(ExpressionSyntax expression, string arguments) => expression switch
        {
            SimpleNameSyntax name => new CallFact(null, name.Identifier.Text, false, arguments),
            MemberAccessExpressionSyntax m => PathOf(m.Expression) is { } path
                ? new CallFact(path, m.Name.Identifier.Text, false, arguments)
                : new CallFact(null, m.Name.Identifier.Text, true, arguments),
            MemberBindingExpressionSyntax b when b.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is { } access =>
                PathOf(access.Expression) is { } path ? new CallFact(path, b.Name.Identifier.Text, false, arguments) : new CallFact(null, b.Name.Identifier.Text, true, arguments),
            _ => null,
        };

        /// <summary>把運算式轉成可以查型別的路徑。陣列元素、運算結果等無法判斷的回傳 null。</summary>
        private static MemberPath? PathOf(ExpressionSyntax expression)
        {
            switch (Unwrap(expression))
            {
                case ThisExpressionSyntax: return new MemberPath(null, "this");
                case BaseExpressionSyntax: return new MemberPath(null, "base");
                case SimpleNameSyntax name: return new MemberPath(null, name.Identifier.Text);
                case ObjectCreationExpressionSyntax creation: return new MemberPath(creation.Type.ToString(), "");
                case CastExpressionSyntax cast: return new MemberPath(cast.Type.ToString(), "");
                case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AsExpression): return new MemberPath(b.Right.ToString(), "");
                case InvocationExpressionSyntax call: return PathOf(call.Expression);
                case AwaitExpressionSyntax wait: return PathOf(wait.Expression);
                case MemberAccessExpressionSyntax m when PathOf(m.Expression) is { } path:
                    return path with { Names = path.Names.Length == 0 ? m.Name.Identifier.Text : path.Names + "." + m.Name.Identifier.Text };
                default: return null;
            }
        }

        private void ReadProperty(SyntaxNode node)
        {
            if (node is not AssignmentExpressionSyntax assignment || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)) return;
            switch (assignment.Left)
            {
                case MemberAccessExpressionSyntax m:
                    owner.AddProperty(new PropertyFact(Strip(m.Expression.ToString()), m.Name.Identifier.Text, ValueOf(assignment.Right)));
                    break;
                // 新版設計工具不寫 this.，視窗標題就是單獨一個 Text = "…"
                case IdentifierNameSyntax { Identifier.Text: "Text" } when assignment.Parent is ExpressionStatementSyntax && !method.Locals.ContainsKey("Text"):
                    owner.AddProperty(new PropertyFact("this", "Text", ValueOf(assignment.Right)));
                    break;
                // new Button { Text = "儲存" }
                case IdentifierNameSyntax name when assignment.Parent is InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax creation }:
                    var target = creation.Parent switch
                    {
                        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax v } => v.Identifier.Text,
                        AssignmentExpressionSyntax a when a.Right == creation => Strip(a.Left.ToString()),
                        _ => null,
                    };
                    if (target is not null) owner.AddProperty(new PropertyFact(target, name.Identifier.Text, ValueOf(assignment.Right)));
                    break;
            }
        }

        private static string ValueOf(ExpressionSyntax value) =>
            Flatten(value) is { HasText: true } text ? text.Text : value is LiteralExpressionSyntax ? value.ToString() : FlatText.Unknown(value.ToString()).Text;

        // ---- Stored Procedure ----

        private void ReadProcedureArgument(InvocationExpressionSyntax invocation)
        {
            // Dapper：conn.Query("PKG.PROC", param, commandType: CommandType.StoredProcedure)
            var arguments = invocation.ArgumentList.Arguments;
            if (arguments.Count > 1 && arguments.Skip(1).Any(a => a.Expression.ToString().EndsWith("CommandType.StoredProcedure", StringComparison.Ordinal)))
                AddProcedure(arguments[0].Expression);
        }

        private void AddProcedure(ExpressionSyntax expression)
        {
            var flat = Flatten(expression);
            // 變數的內容要等字串接完才知道，先記變數名稱
            method.ProcedureNames.Add(new ProcedureName(flat is { HasText: true } ? flat.Text : null, expression.ToString(), Line(expression)));
        }

        // ---- 字串 ----

        private void Visit(SyntaxNode node)
        {
            if (_handlers.Contains(node)) return;
            switch (node)
            {
                case VariableDeclaratorSyntax { Initializer.Value: var value } declarator when TextOf(value) is { } text:
                    CheckSecret(declarator.Identifier.Text, text, value);
                    _strings.Assign(declarator.Identifier.Text, text, Line(value), value.SpanStart);
                    return;
                case AssignmentExpressionSyntax assignment when ReadAssignment(assignment):
                    return;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } invocation when IsBuilderCall(m.Name.Identifier.Text) && BuilderOf(m.Expression) is { } builder:
                    Visit(m.Expression);
                    ReadBuilderCall(builder, m.Name.Identifier.Text, invocation);
                    return;
                case ExpressionSyntax expression when Flatten(expression) is { HasText: true } text:
                    if (Secrets.IsConnectionWithPassword(text.Text)) owner.AddSecret(Line(expression), "程式中的連線字串含密碼");
                    _strings.Standalone(text, Line(expression));
                    return;
            }
            foreach (var child in node.ChildNodes()) Visit(child);
        }

        private bool ReadAssignment(AssignmentExpressionSyntax assignment)
        {
            var target = Strip(assignment.Left.ToString());
            var right = Unwrap(assignment.Right);
            if (assignment.IsKind(SyntaxKind.AddAssignmentExpression)) return Append(target, Flatten(right), right);
            if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)) return false;

            if (_usesProcedure && target.EndsWith("CommandText", StringComparison.Ordinal)) AddProcedure(right);

            // sql = sql + "…"
            if (right is BinaryExpressionSyntax binary && Leftmost(binary) is { } first && Strip(first.ToString()) == target)
            {
                var rest = Flatten(binary);
                return Append(target, rest with { Text = rest.Text[Flatten(first).Text.Length..] }, right);
            }
            if (TextOf(right) is not { } text) return false;

            CheckSecret(target, text, right);
            _strings.Assign(target, text, Line(right), right.SpanStart);
            return true;
        }

        /// <returns>裡面沒有固定文字時回傳 false，讓呼叫端繼續往下找。</returns>
        private bool Append(string target, FlatText text, SyntaxNode node)
        {
            _strings.Append(target, text, Line(node), node.SpanStart, BranchStart(node));
            return text.HasText;
        }

        private void CheckSecret(string name, FlatText text, SyntaxNode node)
        {
            if (Secrets.IsConnectionWithPassword(text.Text)) owner.AddSecret(Line(node), "程式中的連線字串含密碼");
            else if (!text.IsDynamic && Secrets.IsHardCoded(name.Split('.')[^1], text.Text)) owner.AddSecret(Line(node), "程式中疑似寫死的密碼");
        }

        private static bool IsBuilderCall(string name) => name is "Append" or "AppendLine" or "AppendFormat" or "AppendFormatLine";

        /// <summary>sb.Append("a").Append("b") 最前面的 sb。</summary>
        private static string? BuilderOf(ExpressionSyntax expression) => Unwrap(expression) switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } when IsBuilderCall(m.Name.Identifier.Text) => BuilderOf(m.Expression),
            IdentifierNameSyntax or MemberAccessExpressionSyntax => Strip(expression.ToString()),
            _ => null,
        };

        private void ReadBuilderCall(string builder, string name, InvocationExpressionSyntax invocation)
        {
            var arguments = invocation.ArgumentList.Arguments;
            var text = arguments.Count == 0 ? FlatText.Fixed("")
                : name.StartsWith("AppendFormat", StringComparison.Ordinal) ? Format(arguments)
                : Flatten(arguments[0].Expression);
            if (name == "AppendLine") text += new FlatText("\n", false, false);
            _strings.Append(builder, text, Line(invocation), invocation.SpanStart, BranchStart(invocation));
        }

        private static int? BranchStart(SyntaxNode node) =>
            node.Ancestors().TakeWhile(a => a is not (MemberDeclarationSyntax or AnonymousFunctionExpressionSyntax))
                .FirstOrDefault(a => a is IfStatementSyntax or SwitchStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax)?.SpanStart;

        private static FlatText? TextOf(ExpressionSyntax value)
        {
            value = Unwrap(value);
            if (value is ObjectCreationExpressionSyntax creation && creation.Type.ToString().EndsWith("StringBuilder", StringComparison.Ordinal))
                return creation.ArgumentList?.Arguments.FirstOrDefault() is { } first && Flatten(first.Expression) is { HasText: true } start ? start : FlatText.Fixed("");
            return Flatten(value) is { HasText: true } text ? text : null;
        }

        private static ExpressionSyntax Leftmost(BinaryExpressionSyntax binary)
        {
            var left = binary.Left;
            while (left is BinaryExpressionSyntax inner) left = inner.Left;
            return left;
        }
    }

    // ---- 共用 ----

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax p) expression = p.Expression;
        return expression;
    }

    private static string Strip(string target) => target.StartsWith("this.", StringComparison.Ordinal) ? target[5..] : target;

    private static FlatText Flatten(ExpressionSyntax expression)
    {
        switch (Unwrap(expression))
        {
            case LiteralExpressionSyntax literal when literal.Token.Value is string or char:
                return FlatText.Fixed(literal.Token.ValueText);
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                return Flatten(binary.Left) + Flatten(binary.Right);
            case InterpolatedStringExpressionSyntax interpolated:
                return interpolated.Contents.Aggregate(FlatText.Fixed(""), (text, part) => text + (part switch
                {
                    InterpolatedStringTextSyntax t => FlatText.Fixed(t.TextToken.ValueText),
                    InterpolationSyntax i => Flatten(i.Expression),
                    _ => FlatText.Fixed(""),
                }));
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } call:
                var name = m.Name.Identifier.Text;
                if (m.Expression.ToString() is "string" or "String" or "System.String")
                {
                    if (name == "Format") return Format(call.ArgumentList.Arguments);
                    if (name == "Concat") return call.ArgumentList.Arguments.Aggregate(new FlatText("", false, false), (text, a) => text + Flatten(a.Expression));
                }
                // "…".Replace("@x", y)、"…".Trim()：本文還是前面那段字串
                if (name is "Replace" or "Trim" or "TrimEnd" or "TrimStart" or "ToString" && Flatten(m.Expression) is { HasText: true } text)
                    return text with { IsDynamic = text.IsDynamic || name == "Replace" };
                break;
            case MemberAccessExpressionSyntax newLine when newLine.ToString().EndsWith("Environment.NewLine", StringComparison.Ordinal):
                return new FlatText("\n", false, false);
        }
        return FlatText.Unknown(expression.ToString());
    }

    private static FlatText Format(SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        var start = arguments.Count > 1 && Flatten(arguments[0].Expression) is { HasText: false } ? 1 : 0;
        if (arguments.Count == 0) return FlatText.Fixed("");
        return Flatten(arguments[start].Expression).Format(arguments.Skip(start + 1).Select(a => Flatten(a.Expression).Text));
    }
}
