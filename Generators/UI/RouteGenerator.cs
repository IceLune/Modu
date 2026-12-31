using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Modu.UI.Generators
{
    /// <summary>按当前程序集的具体视图生成强类型导航入口。</summary>
    [Generator]
    public sealed class RouteGenerator : ISourceGenerator
    {
        private static readonly DiagnosticDescriptor SelfShutdown = new(
            "FUI002", "生命周期等待自身关闭", "请调用 {0}() 后结束回调，等待当前上下文关闭会阻塞导航",
            "Modu.UI", DiagnosticSeverity.Error, true);

        private static readonly DiagnosticDescriptor ServiceShutdown = new(
            "FUI003", "检查生命周期中的服务关闭", "请确认关闭范围不含当前上下文，否则应由外层流程等待关闭",
            "Modu.UI", DiagnosticSeverity.Warning, true);

        private sealed class Receiver : ISyntaxReceiver
        {
            internal readonly List<ClassDeclarationSyntax> Candidates = new();

            internal readonly List<TypeSyntax> ViewReferences = new();
            internal readonly List<InvocationExpressionSyntax> ShutdownCalls = new();

            public void OnVisitSyntaxNode(SyntaxNode node)
            {
                if (node is ClassDeclarationSyntax { BaseList: not null } type)
                    Candidates.Add(type);
                else if (node is GenericNameSyntax { Arity: 1 } method &&
                         method.Identifier.ValueText is "PushAsync" or "ReplaceAsync" or "ResetAsync" or
                             "OpenAsync" or "EnqueueAsync")
                    ViewReferences.Add(method.TypeArgumentList.Arguments[0]);
                else if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call &&
                         access.Name.Identifier.ValueText is "ShutdownAsync" or "SignOutAsync")
                    ShutdownCalls.Add(call);
            }
        }

        /// <inheritdoc/>
        public void Initialize(GeneratorInitializationContext context) =>
            context.RegisterForSyntaxNotifications(() => new Receiver());

        /// <inheritdoc/>
        public void Execute(GeneratorExecutionContext context)
        {
            var compilation = context.Compilation;
            if (compilation.GetTypeByMetadataName("Modu.UI.PageView`1") == null ||
                context.SyntaxReceiver is not Receiver receiver)
                return;

            foreach (var call in receiver.ShutdownCalls)
                CheckShutdown(context, call);

            var popups = new SortedDictionary<string, (string args, string result)>(StringComparer.Ordinal);
            var parameters = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            foreach (var candidate in receiver.Candidates)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var model = compilation.GetSemanticModel(candidate.SyntaxTree);
                if (model.GetDeclaredSymbol(candidate) is not INamedTypeSymbol view ||
                    view.IsAbstract || view.IsGenericType || !seen.Add(view) ||
                    !compilation.IsSymbolAccessibleWithin(view, compilation.Assembly))
                    continue;

                CollectRoute(compilation, view, parameters, popups);
            }

            // 在调用程序集生成内部扩展，避免跨程序集重复导出。
            foreach (var reference in receiver.ViewReferences)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var model = compilation.GetSemanticModel(reference.SyntaxTree);
                if (model.GetTypeInfo(reference).Type is INamedTypeSymbol view && !view.IsGenericType &&
                    !view.IsAbstract && seen.Add(view))
                    CollectRoute(compilation, view, parameters, popups);
            }

            if (parameters.Count > 0)
                GeneratePages(context, parameters);
            if (popups.Count > 0)
                GeneratePopups(context, popups.Values);
        }

        // 只诊断参与异步生命周期完成的调用，不限制外部流程在回调挂起期间关闭。
        private static void CheckShutdown(GeneratorExecutionContext context, InvocationExpressionSyntax call)
        {
            var model = context.Compilation.GetSemanticModel(call.SyntaxTree);
            if (model.GetEnclosingSymbol(call.SpanStart) is not IMethodSymbol { IsOverride: true } method ||
                method.Name is not ("OnWillOpen" or "OnWillClose") ||
                model.GetSymbolInfo(call).Symbol is not IMethodSymbol target)
                return;

            var view = method.ContainingType;
            var root = context.Compilation.GetTypeByMetadataName("Modu.UI.UIView");
            while (view != null && !SymbolEqualityComparer.Default.Equals(view, root))
                view = view.BaseType;
            if (view == null)
                return;

            SyntaxNode expression = call;
            while (expression.Parent is ParenthesizedExpressionSyntax)
                expression = expression.Parent;
            if (expression.Parent is not (AwaitExpressionSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax))
                return;

            var type = target.ContainingType.ToDisplayString();
            if (type is not ("Modu.UI.IUIContext" or "Modu.UI.UIContext" or
                "Modu.UI.IUIService" or "Modu.UI.UIService"))
                return;
            var receiver = ((MemberAccessExpressionSyntax)call.Expression).Expression;
            if (model.GetSymbolInfo(receiver).Symbol is IPropertySymbol property &&
                SymbolEqualityComparer.Default.Equals(property.ContainingType, root) && property.Name == "Context")
            {
                var request = target.Name == "ShutdownAsync" ? "RequestShutdown" : "RequestSignOut";
                context.ReportDiagnostic(Diagnostic.Create(SelfShutdown, call.GetLocation(), request));
            }
            else
                context.ReportDiagnostic(Diagnostic.Create(ServiceShutdown, call.GetLocation()));
        }

        private static void GeneratePages(GeneratorExecutionContext context, IEnumerable<string> parameters)
        {
            var source = new StringBuilder("// <auto-generated/>\ninternal static class UIPageExtensions\n{\n");
            foreach (var args in parameters)
            {
                foreach (var name in new[] { "PushAsync", "ReplaceAsync", "ResetAsync" })
                {
                    source.AppendLine("    internal static global::Cysharp.Threading.Tasks.UniTask<global::Modu.UI.PageHandle>")
                        .AppendLine($"        {name}<TPage>(this global::Modu.UI.IUIContext ui, {args} args,")
                        .AppendLine("            global::System.Threading.CancellationToken token = default)")
                        .AppendLine($"        where TPage : global::Modu.UI.PageView<{args}> =>")
                        .AppendLine($"        ui.{name}<TPage, {args}>(args, token);");
                }
            }
            source.AppendLine("}");
            context.AddSource("UI.Pages.g.cs", SourceText.From(source.ToString(), Encoding.UTF8));
        }

        // 参数相同但结果不同的重载分属不同静态类，编译器通过 TPopup 的基类约束选择。
        private static void GeneratePopups(GeneratorExecutionContext context,
            IEnumerable<(string args, string result)> signatures)
        {
            var source = new StringBuilder("// <auto-generated/>\nusing Modu.UI;\nusing Cysharp.Threading.Tasks;\n");
            var index = 0;
            foreach (var (args, result) in signatures)
            {
                var input = args == null ? "" : $"{args} args, ";
                var value = args == null ? "global::Modu.UI.Unit.Value" : "args";
                var types = $"TPopup, {args ?? "global::Modu.UI.Unit"}, {result}";
                var constraint = args == null ? $"PopupView<{result}>" : $"PopupView<{args}, {result}>";
                source.AppendLine($"internal static class UIPopupExtensions{index++}").AppendLine("{");
                foreach (var name in new[] { "OpenAsync", "EnqueueAsync" })
                {
                    var output = name == "OpenAsync" ? "PopupHandle" : "PopupOutcome";
                    var queue = name == "EnqueueAsync";
                    var options = queue
                        ? "string eventId, PageHandle owner, int priority = 0, float seconds = 30, global::System.Func<bool> eligible = null"
                        : "UIHandle owner = null";
                    var pass = queue ? "eventId, owner, priority, seconds, eligible" : "owner";
                    source.AppendLine($"    internal static UniTask<{output}<{result}>> {name}<TPopup>(")
                        .AppendLine($"        this IUIContext ui, {input}{options},")
                        .AppendLine("        global::System.Threading.CancellationToken token = default)")
                        .AppendLine($"        where TPopup : {constraint} =>")
                        .AppendLine($"        ui.{name}<{types}>({value}, {pass}, token);");
                }
                source.AppendLine("}");
            }
            context.AddSource("UI.Popups.g.cs", SourceText.From(source.ToString(), Encoding.UTF8));
        }

        // 从最近的基类开始，保留中间泛型基类替换后的实参。
        private static void CollectRoute(Compilation compilation, INamedTypeSymbol view, ISet<string> parameters,
            IDictionary<string, (string args, string result)> popups)
        {
            for (var type = view.BaseType; type != null; type = type.BaseType)
            {
                if (type.Name != "PageView" && type.Name != "PopupView")
                    continue;
                var expected = compilation.GetTypeByMetadataName("Modu.UI." + type.MetadataName);
                if (!SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, expected))
                    continue;
                foreach (var argument in type.TypeArguments)
                    if (!compilation.IsSymbolAccessibleWithin(argument, compilation.Assembly))
                        return;

                var format = SymbolDisplayFormat.FullyQualifiedFormat;
                if (type.Name == "PageView")
                {
                    if (type.Arity == 1)
                        parameters.Add(type.TypeArguments[0].ToDisplayString(format));
                    return;
                }

                var args = type.Arity == 2 ? type.TypeArguments[0].ToDisplayString(format) : null;
                var result = type.TypeArguments[type.Arity - 1].ToDisplayString(format);
                popups[type.ToDisplayString(format)] = (args, result);
                return;
            }
        }
    }
}
