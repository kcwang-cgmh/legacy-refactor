using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace LegacyScan;

/// <summary>把一個 VB.NET 檔案轉成事實，產出的內容和 <see cref="CSharpReader"/> 相同。</summary>
internal static class VisualBasicReader
{
    public static FileFacts Read(SourceFile file)
    {
        var tree = VisualBasicSyntaxTree.ParseText(file.Text);
        var root = tree.GetRoot();
        var facts = new FileFacts { SyntaxErrors = tree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error) };

        foreach (var import in root.DescendantNodes().OfType<SimpleImportsClauseSyntax>())
            facts.Imports.Add(new TypeUse(import.Name.ToString(), null, Line(import)));

        foreach (var type in root.DescendantNodes().OfType<TypeBlockSyntax>())
            facts.Types.Add(new TypeReader(file, facts).Read(type));

        return facts;
    }

    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static int EndLine(SyntaxNode node) => node.GetLocation().GetLineSpan().EndLinePosition.Line + 1;

    private sealed class TypeReader(SourceFile file, FileFacts facts)
    {
        private TypePart _part = null!;

        public TypePart Read(TypeBlockSyntax type)
        {
            _part = new TypePart
            {
                Name = type.BlockStatement.Identifier.ValueText,
                Container = string.Join('.', type.Ancestors().Reverse().Select(a => a switch
                {
                    NamespaceBlockSyntax ns => ns.NamespaceStatement.Name.ToString(),
                    TypeBlockSyntax outer => outer.BlockStatement.Identifier.ValueText,
                    _ => "",
                }).Where(n => n.Length > 0)),
                Kind = type switch { InterfaceBlockSyntax => TypeKind.Interface, ModuleBlockSyntax => TypeKind.Module, _ => TypeKind.Class },
                File = file.Path,
                Line = Line(type),
                IsVisualBasic = true,
                IsAbstract = type.BlockStatement.Modifiers.Any(SyntaxKind.MustInheritKeyword),
            };
            _part.Bases.AddRange(type.Inherits.SelectMany(i => i.Types).Concat(type.Implements.SelectMany(i => i.Types)).Select(t => t.ToString()));

            foreach (var member in type.Members) ReadMember(member);
            ReadUses(type);
            return _part;
        }

        private void ReadMember(StatementSyntax member)
        {
            switch (member)
            {
                case MethodBlockSyntax m:
                    var statement = m.SubOrFunctionStatement;
                    var name = statement.Identifier.ValueText;
                    AddMember(name, TypeOf(statement.AsClause), m, false);
                    ReadBody(name, m, statement.ParameterList, statement.Modifiers.Any(SyntaxKind.OverridesKeyword), m.Statements);
                    foreach (var item in statement.HandlesClause?.Events ?? [])
                    {
                        var target = item.EventContainer is KeywordEventContainerSyntax ? "this" : item.EventContainer.ToString();
                        AddHook(new HookFact(target, item.EventMember.Identifier.ValueText, new CallFact(null, name, false, ""), null, file.Path, Line(m), true));
                    }
                    break;
                case ConstructorBlockSyntax c:
                    ReadBody("建構子", c, c.SubNewStatement.ParameterList, false, c.Statements);
                    break;
                case PropertyBlockSyntax p:
                    AddMember(p.PropertyStatement.Identifier.ValueText, TypeOf(p.PropertyStatement.AsClause), p, false);
                    ReadBody(p.PropertyStatement.Identifier.ValueText, p, null, false, p.Accessors);
                    break;
                case PropertyStatementSyntax p:
                    AddMember(p.Identifier.ValueText, TypeOf(p.AsClause), p, false);
                    if (p.Initializer is not null) ReadBody(p.Identifier.ValueText, p, null, false, [p.Initializer]);
                    break;
                case FieldDeclarationSyntax f:
                    foreach (var declarator in f.Declarators)
                    {
                        foreach (var id in declarator.Names) AddMember(id.Identifier.ValueText, TypeOf(declarator.AsClause), declarator, true);
                        if (declarator.Initializer is not null || declarator.AsClause is AsNewClauseSyntax)
                            ReadBody(declarator.Names[0].Identifier.ValueText, declarator, null, false, [declarator]);
                    }
                    break;
                case DeclareStatementSyntax d:
                    _part.NativeCalls.Add(new NativeCall(d.LibraryName.Token.ValueText, Line(d)));
                    ReadBody(d.Identifier.ValueText, d, null, false, []);
                    break;
                case MethodBlockBaseSyntax m:
                    ReadBody("運算子", m, null, false, m.Statements);
                    break;
            }
        }

        private void AddMember(string name, string? type, SyntaxNode node, bool isField) =>
            _part.Members.Add(new MemberFact(name, type ?? "Object", Line(node), isField));

        private void ReadBody(string name, SyntaxNode node, ParameterListSyntax? parameters, bool isOverride, IEnumerable<SyntaxNode> bodies)
        {
            var method = new MethodFact { Name = name, File = file.Path, Line = Line(node), EndLine = EndLine(node), IsOverride = isOverride, IsCallable = node is MethodBlockSyntax, Locals = new(StringComparer.OrdinalIgnoreCase) };
            foreach (var p in parameters?.Parameters ?? [])
            {
                method.Parameters.Add(p.Identifier.Identifier.ValueText);
                method.Locals[p.Identifier.Identifier.ValueText] = new LocalFact(TypeOf(p.AsClause), null);
            }
            new BodyReader(this, method).Read(bodies.ToList());
            _part.Methods.Add(method);
        }

        public MethodFact ReadInline(LambdaExpressionSyntax lambda, MethodFact outer)
        {
            var method = new MethodFact
            {
                Name = $"匿名方法（第 {Line(lambda)} 行）",
                File = file.Path,
                Line = Line(lambda),
                EndLine = EndLine(lambda),
                Locals = new Dictionary<string, LocalFact>(outer.Locals, StringComparer.OrdinalIgnoreCase),
            };
            new BodyReader(this, method).Read(lambda.ChildNodes().Where(n => n is not LambdaHeaderSyntax).ToList());
            _part.Methods.Add(method);
            return method;
        }

        public void AddHook(HookFact hook) => _part.Hooks.Add(hook);

        public void AddProperty(PropertyFact property) => _part.Properties.Add(property);

        public void AddSecret(int line, string reason) => facts.Secrets.Add(new SecretFact(file.Path, line, reason));

        public string Path => file.Path;

        private void ReadUses(TypeBlockSyntax type)
        {
            foreach (var node in type.DescendantNodes(n => n == type || n is not TypeBlockSyntax))
            {
                if (node is MemberAccessExpressionSyntax { Expression: { } target } access && IsDottedName(target))
                    _part.Uses.Add(new TypeUse(target.ToString(), access.Name.Identifier.ValueText, Line(access)));
                else if (node is TypeSyntax name and not PredefinedTypeSyntax && name.Parent is not TypeSyntax && SyntaxFacts.IsInTypeOnlyContext(name))
                    _part.Uses.Add(new TypeUse(name.ToString(), null, Line(name)));
                else if (node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var function } } call && function.Equals("CreateObject", StringComparison.OrdinalIgnoreCase))
                    _part.Uses.Add(new TypeUse("CreateObject", call.ArgumentList?.Arguments.FirstOrDefault()?.ToString().Trim('"'), Line(call)));
            }
        }

        private static bool IsDottedName(ExpressionSyntax e) =>
            e is IdentifierNameSyntax || e is MemberAccessExpressionSyntax { Expression: { } inner } && IsDottedName(inner);
    }

    private sealed class BodyReader(TypeReader owner, MethodFact method)
    {
        private readonly StringTracker _strings = new(method.Strings, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<SyntaxNode> _handlers = [];
        private bool _usesProcedure;

        public void Read(List<SyntaxNode> bodies)
        {
            var nodes = bodies.SelectMany(b => b.DescendantNodesAndSelf()).ToList();
            foreach (var declarator in nodes.OfType<VariableDeclaratorSyntax>()) ReadLocal(declarator);
            foreach (var hook in nodes.OfType<AddRemoveHandlerStatementSyntax>())
                if (hook.IsKind(SyntaxKind.AddHandlerStatement) && !hook.Ancestors().Any(_handlers.Contains)) ReadHook(hook);
            _usesProcedure = nodes.OfType<MemberAccessExpressionSyntax>().Any(IsProcedureType);

            foreach (var node in bodies.SelectMany(b => b.DescendantNodesAndSelf(n => !_handlers.Contains(n))))
            {
                if (_handlers.Contains(node)) continue;
                ReadCall(node);
                ReadProperty(node);
            }
            foreach (var body in bodies) Visit(body);
            _strings.FinishAll();
        }

        private static bool IsProcedureType(SyntaxNode node) => node.ToString().EndsWith("CommandType.StoredProcedure", StringComparison.OrdinalIgnoreCase);

        private void ReadLocal(VariableDeclaratorSyntax declarator)
        {
            if (declarator.Parent is FieldDeclarationSyntax) return;
            foreach (var name in declarator.Names)
                method.Locals[name.Identifier.ValueText] = TypeOf(declarator.AsClause) is { } type
                    ? new LocalFact(type, null)
                    : new LocalFact(null, declarator.Initializer is { } init ? PathOf(init.Value) : null);
        }

        // ---- 事件 ----

        private void ReadHook(AddRemoveHandlerStatementSyntax statement)
        {
            var (target, name) = Unwrap(statement.EventExpression) switch
            {
                MemberAccessExpressionSyntax m => (TargetOf(m), m.Name.Identifier.ValueText),
                IdentifierNameSyntax id => ("this", id.Identifier.ValueText),
                _ => ("", ""),
            };
            if (name == "") return;

            var handler = Unwrap(statement.DelegateExpression);
            if (handler is ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var only] }) handler = Unwrap(only.GetExpression());

            if (handler is LambdaExpressionSyntax lambda)
            {
                _handlers.Add(lambda);
                owner.AddHook(new HookFact(target, name, null, owner.ReadInline(lambda, method), owner.Path, Line(statement), true));
            }
            else if (handler is UnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } address && CallOf(address.Operand, "") is { } call)
            {
                _handlers.Add(statement.DelegateExpression);
                owner.AddHook(new HookFact(target, name, call, null, owner.Path, Line(statement), true));
            }
        }

        // ---- 呼叫與屬性 ----

        private void ReadCall(SyntaxNode node)
        {
            switch (node)
            {
                case InvocationExpressionSyntax { Expression: { } target } invocation:
                    if (CallOf(target, PackStrings(invocation.ArgumentList, Catalog.ShowsMessage(target.ToString()))) is { } call) method.Calls.Add(call);
                    var arguments = invocation.ArgumentList?.Arguments ?? [];
                    if (arguments.Count > 1 && arguments.Skip(1).Any(a => a.GetExpression() is { } e && IsProcedureType(e))) AddProcedure(arguments[0].GetExpression());
                    break;
                case ObjectCreationExpressionSyntax creation:
                    method.Calls.Add(new CallFact(new MemberPath(creation.Type.ToString(), ""), "建構子", false, PackStrings(creation.ArgumentList)));
                    if (_usesProcedure && creation.Type.ToString().EndsWith("Command", StringComparison.OrdinalIgnoreCase)
                        && creation.ArgumentList?.Arguments.FirstOrDefault()?.GetExpression() is { } first) AddProcedure(first);
                    break;
                case MemberAccessExpressionSyntax { Parent: not InvocationExpressionSyntax } or IdentifierNameSyntax { Parent: not (MemberAccessExpressionSyntax or InvocationExpressionSyntax) }:
                    if (!SyntaxFacts.IsInTypeOnlyContext((ExpressionSyntax)node) && CallOf((ExpressionSyntax)node, "") is { } read
                        && !(read.Receiver is null && method.Locals.ContainsKey(read.Name))) method.Calls.Add(read);
                    break;
            }
        }

        /// <param name="keepsFirst">MsgBox(message, …, "確認") 的第一個引數是變數也要記下來，才不會把標題當成訊息。</param>
        private static string PackStrings(ArgumentListSyntax? arguments, bool keepsFirst = false) =>
            CallFact.PackArguments((arguments?.Arguments ?? []).Select((a, i) => (i, a.GetExpression() is { } e ? Flatten(e) : default))
                .Where(a => a.Item2.HasText || keepsFirst && a.i == 0 && a.Item2.Text is not null).Select(a => (a.i, a.Item2.Text)));

        private static CallFact? CallOf(ExpressionSyntax expression, string arguments) => expression switch
        {
            SimpleNameSyntax name => new CallFact(null, name.Identifier.ValueText, false, arguments),
            MemberAccessExpressionSyntax m => (m.Expression ?? WithTarget(m)) is { } target && PathOf(target) is { } path
                ? new CallFact(path, m.Name.Identifier.ValueText, false, arguments)
                : new CallFact(null, m.Name.Identifier.ValueText, true, arguments),
            _ => null,
        };

        private static MemberPath? PathOf(ExpressionSyntax expression)
        {
            switch (Unwrap(expression))
            {
                case MeExpressionSyntax or MyClassExpressionSyntax: return new MemberPath(null, "this");
                case MyBaseExpressionSyntax: return new MemberPath(null, "base");
                case SimpleNameSyntax name: return new MemberPath(null, name.Identifier.ValueText);
                case ObjectCreationExpressionSyntax creation: return new MemberPath(creation.Type.ToString(), "");
                case CastExpressionSyntax cast: return new MemberPath(cast.Type.ToString(), "");
                case InvocationExpressionSyntax { Expression: { } target }: return PathOf(target);
                case AwaitExpressionSyntax wait: return PathOf(wait.Expression);
                case MemberAccessExpressionSyntax m when (m.Expression ?? WithTarget(m)) is { } target && PathOf(target) is { } path:
                    var member = m.Name.Identifier.ValueText;
                    return path with { Names = path.Names.Length == 0 ? member : path.Names + "." + member };
                default: return null;
            }
        }

        private void ReadProperty(SyntaxNode node)
        {
            switch (node)
            {
                case AssignmentStatementSyntax { Left: MemberAccessExpressionSyntax m } assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentStatement):
                    owner.AddProperty(new PropertyFact(TargetOf(m), m.Name.Identifier.ValueText, ValueOf(assignment.Right)));
                    break;
                // New Button With {.Text = "儲存"}
                case NamedFieldInitializerSyntax { Parent.Parent: ObjectCreationExpressionSyntax creation } field:
                    var target = creation.Parent switch
                    {
                        AsNewClauseSyntax { Parent: VariableDeclaratorSyntax v } => v.Names[0].Identifier.ValueText,
                        EqualsValueSyntax { Parent: VariableDeclaratorSyntax v } => v.Names[0].Identifier.ValueText,
                        AssignmentStatementSyntax a => Strip(a.Left.ToString()),
                        _ => null,
                    };
                    if (target is not null) owner.AddProperty(new PropertyFact(target, field.Name.Identifier.ValueText, ValueOf(field.Expression)));
                    break;
            }
        }

        private static string ValueOf(ExpressionSyntax value) =>
            Flatten(value) is { HasText: true } text ? text.Text : value is LiteralExpressionSyntax ? value.ToString().ToLowerInvariant() : FlatText.Unknown(value.ToString()).Text;

        private void AddProcedure(ExpressionSyntax expression)
        {
            var flat = Flatten(expression);
            method.ProcedureNames.Add(new ProcedureName(flat is { HasText: true } ? flat.Text : null, expression.ToString(), Line(expression)));
        }

        // ---- 字串 ----

        private void Visit(SyntaxNode node)
        {
            if (_handlers.Contains(node)) return;
            switch (node)
            {
                case VariableDeclaratorSyntax { AsClause: AsNewClauseSyntax { NewExpression: ObjectCreationExpressionSyntax creation } } declarator when TextOf(creation) is { } text:
                    _strings.Assign(declarator.Names[0].Identifier.ValueText, text, Line(creation), creation.SpanStart);
                    return;
                case VariableDeclaratorSyntax { Initializer.Value: var value } declarator when TextOf(value) is { } text:
                    CheckSecret(declarator.Names[0].Identifier.ValueText, text, value);
                    _strings.Assign(declarator.Names[0].Identifier.ValueText, text, Line(value), value.SpanStart);
                    return;
                case AssignmentStatementSyntax assignment when ReadAssignment(assignment):
                    return;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } invocation when IsBuilderCall(m.Name.Identifier.ValueText) && BuilderOf(m) is { } builder:
                    if (m.Expression is not null) Visit(m.Expression);
                    ReadBuilderCall(builder, m.Name.Identifier.ValueText, invocation);
                    return;
                case ExpressionSyntax expression when Flatten(expression) is { HasText: true } text:
                    if (Secrets.IsConnectionWithPassword(text.Text)) owner.AddSecret(Line(expression), "程式中的連線字串含密碼");
                    _strings.Standalone(text, Line(expression));
                    return;
            }
            foreach (var child in node.ChildNodes()) Visit(child);
        }

        private bool ReadAssignment(AssignmentStatementSyntax assignment)
        {
            var target = assignment.Left is MemberAccessExpressionSyntax m ? $"{TargetOf(m)}.{m.Name}" : Strip(assignment.Left.ToString());
            var right = Unwrap(assignment.Right);
            if (assignment.IsKind(SyntaxKind.ConcatenateAssignmentStatement) || assignment.IsKind(SyntaxKind.AddAssignmentStatement))
                return Append(target, Flatten(right), right);
            if (!assignment.IsKind(SyntaxKind.SimpleAssignmentStatement)) return false;

            if (_usesProcedure && target.EndsWith("CommandText", StringComparison.OrdinalIgnoreCase)) AddProcedure(right);

            // sql = sql & "…"
            if (right is BinaryExpressionSyntax binary && Leftmost(binary) is { } first && Strip(first.ToString()).Equals(target, StringComparison.OrdinalIgnoreCase))
            {
                var rest = Flatten(binary);
                return Append(target, rest with { Text = rest.Text[Flatten(first).Text.Length..] }, right);
            }
            if (TextOf(right) is not { } text) return false;

            CheckSecret(target, text, right);
            _strings.Assign(target, text, Line(right), right.SpanStart);
            return true;
        }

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

        private static bool IsBuilderCall(string name) => name.ToUpperInvariant() is "APPEND" or "APPENDLINE" or "APPENDFORMAT";

        private static string? BuilderOf(MemberAccessExpressionSyntax append) =>
            append.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } && IsBuilderCall(m.Name.Identifier.ValueText) ? BuilderOf(m) : TargetOf(append);

        private void ReadBuilderCall(string builder, string name, InvocationExpressionSyntax invocation)
        {
            var arguments = (invocation.ArgumentList?.Arguments ?? []).Select(a => a.GetExpression()).OfType<ExpressionSyntax>().ToList();
            var text = arguments.Count == 0 ? FlatText.Fixed("")
                : name.Equals("AppendFormat", StringComparison.OrdinalIgnoreCase) ? Format(arguments)
                : Flatten(arguments[0]);
            if (name.Equals("AppendLine", StringComparison.OrdinalIgnoreCase)) text += new FlatText("\n", false, false);
            _strings.Append(builder, text, Line(invocation), invocation.SpanStart, BranchStart(invocation));
        }

        private static int? BranchStart(SyntaxNode node) =>
            node.Ancestors().TakeWhile(a => a is not (MethodBlockBaseSyntax or LambdaExpressionSyntax))
                .FirstOrDefault(a => a is MultiLineIfBlockSyntax or SingleLineIfStatementSyntax or SelectBlockSyntax or ForOrForEachBlockSyntax or WhileBlockSyntax or DoLoopBlockSyntax)?.SpanStart;

        private static FlatText? TextOf(ExpressionSyntax value)
        {
            value = Unwrap(value);
            if (value is ObjectCreationExpressionSyntax creation && creation.Type.ToString().EndsWith("StringBuilder", StringComparison.OrdinalIgnoreCase))
                return creation.ArgumentList?.Arguments.FirstOrDefault()?.GetExpression() is { } first && Flatten(first) is { HasText: true } start ? start : FlatText.Fixed("");
            return Flatten(value) is { HasText: true } text ? text : null;
        }

        private static ExpressionSyntax Leftmost(BinaryExpressionSyntax binary)
        {
            var left = binary.Left;
            while (left is BinaryExpressionSyntax inner) left = inner.Left;
            return left;
        }

        /// <summary>With cmd 區塊裡的 .CommandText，前面省略的就是 cmd。</summary>
        private static ExpressionSyntax? WithTarget(SyntaxNode node) =>
            node.Ancestors().OfType<WithBlockSyntax>().FirstOrDefault()?.WithStatement.Expression;

        private static string TargetOf(MemberAccessExpressionSyntax access) => Strip((access.Expression ?? WithTarget(access))?.ToString() ?? "");
    }

    // ---- 共用 ----

    private static string? TypeOf(AsClauseSyntax? clause) => clause switch
    {
        SimpleAsClauseSyntax simple => simple.Type.ToString(),
        AsNewClauseSyntax { NewExpression: ObjectCreationExpressionSyntax creation } => creation.Type.ToString(),
        _ => null,
    };

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax p) expression = p.Expression;
        return expression;
    }

    private static string Strip(string target) =>
        target.StartsWith("Me.", StringComparison.OrdinalIgnoreCase) ? target[3..] : target.Equals("Me", StringComparison.OrdinalIgnoreCase) ? "this" : target;

    private static FlatText Flatten(ExpressionSyntax expression)
    {
        switch (Unwrap(expression))
        {
            case LiteralExpressionSyntax { Token.Value: string or char } literal:
                return FlatText.Fixed(literal.Token.ValueText);
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) || binary.IsKind(SyntaxKind.ConcatenateExpression):
                return Flatten(binary.Left) + Flatten(binary.Right);
            case InterpolatedStringExpressionSyntax interpolated:
                return interpolated.Contents.Aggregate(FlatText.Fixed(""), (text, part) => text + (part switch
                {
                    InterpolatedStringTextSyntax t => FlatText.Fixed(t.TextToken.ValueText),
                    InterpolationSyntax i => Flatten(i.Expression),
                    _ => FlatText.Fixed(""),
                }));
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: { } target } m } call:
                var name = m.Name.Identifier.ValueText;
                var arguments = (call.ArgumentList?.Arguments ?? []).Select(a => a.GetExpression()).OfType<ExpressionSyntax>().ToList();
                if (target.ToString().Equals("String", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Equals("Format", StringComparison.OrdinalIgnoreCase)) return Format(arguments);
                    if (name.Equals("Concat", StringComparison.OrdinalIgnoreCase)) return arguments.Aggregate(new FlatText("", false, false), (text, a) => text + Flatten(a));
                }
                if (name.ToUpperInvariant() is "REPLACE" or "TRIM" or "TRIMEND" or "TRIMSTART" or "TOSTRING" && Flatten(target) is { HasText: true } inner)
                    return inner with { IsDynamic = inner.IsDynamic || name.Equals("Replace", StringComparison.OrdinalIgnoreCase) };
                break;
            case IdentifierNameSyntax { Identifier.ValueText: var id } when id.ToUpperInvariant() is "VBCRLF" or "VBNEWLINE" or "VBLF" or "VBTAB":
            case MemberAccessExpressionSyntax newLine when newLine.ToString().EndsWith("Environment.NewLine", StringComparison.OrdinalIgnoreCase):
                return new FlatText("\n", false, false);
        }
        return FlatText.Unknown(expression.ToString());
    }

    private static FlatText Format(IReadOnlyList<ExpressionSyntax> arguments)
    {
        if (arguments.Count == 0) return FlatText.Fixed("");
        var start = arguments.Count > 1 && !Flatten(arguments[0]).HasText ? 1 : 0;
        return Flatten(arguments[start]).Format(arguments.Skip(start + 1).Select(a => Flatten(a).Text));
    }
}
