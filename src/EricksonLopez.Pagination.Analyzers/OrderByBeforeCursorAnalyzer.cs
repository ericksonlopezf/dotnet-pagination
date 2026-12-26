// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EricksonLopez.Pagination.Analyzers;

/// <summary>
/// Provides a diagnostic analyzer that warns when ordering methods are invoked before <c>Keyset</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OrderByBeforeCursorAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for ordering before keyset cursor pagination.
    /// </summary>
    public const string DiagnosticId = "PAG004";
    private const string Category = "Usage";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "OrderBy before Cursor Pagination",
        "Calling '{0}' before '{1}' causes multiple ORDER BY clauses. Use Keyset().Ascending() instead.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Cursor pagination applies its own ordering. Do not use OrderBy on the query before applying cursor pagination.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.Analyzers/README.md#pag004");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
            return;

        var methodName = memberAccess.Name.Identifier.Text;
        if (methodName != "Keyset")
            return;

        var methodSymbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (methodSymbol is not null && !AnalyzerHelpers.IsPaginationMethod(methodSymbol))
            return;

        if (HasInvalidOrderMethodInChain(
                memberAccess.Expression,
                context.SemanticModel,
                invocation.SpanStart,
                new HashSet<SyntaxNode>(),
                0,
                context.CancellationToken,
                out var invalidMethod))
        {
            var diagnostic = Diagnostic.Create(Rule, memberAccess.Name.GetLocation(), invalidMethod, methodName);
            context.ReportDiagnostic(diagnostic);
        }
    }

    private static bool HasInvalidOrderMethodInChain(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        int siteSpanStart,
        HashSet<SyntaxNode> visited,
        int depth,
        CancellationToken cancellationToken,
        out string invalidMethod)
    {
        invalidMethod = string.Empty;
        if (depth > 20)
            return false;

        while (true)
        {
            if (!visited.Add(expression))
                return false;

            if (expression is InvocationExpressionSyntax invocation &&
                invocation.Expression is MemberAccessExpressionSyntax memberAccess)
            {
                var name = memberAccess.Name.Identifier.Text;
                if (name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "ApplySort")
                {
                    invalidMethod = name;
                    return true;
                }

                expression = memberAccess.Expression;
            }
            else if (expression is MemberAccessExpressionSyntax member)
            {
                expression = member.Expression;
            }
            else if (expression is IdentifierNameSyntax identifierName)
            {
                var symbol = semanticModel.GetSymbolInfo(identifierName, cancellationToken).Symbol;
                if (symbol is ILocalSymbol localSymbol)
                {
                    var latest = AnalyzerHelpers.FindLatestAssignedExpressionBefore(
                        localSymbol,
                        siteSpanStart,
                        identifierName,
                        semanticModel,
                        cancellationToken);

                    if (latest is not null &&
                        HasInvalidOrderMethodInChain(latest, semanticModel, latest.SpanStart, visited, depth + 1, cancellationToken, out invalidMethod))
                    {
                        return true;
                    }
                }

                var exprType = semanticModel.GetTypeInfo(expression, cancellationToken).Type;
                if (AnalyzerHelpers.IsOrderedQueryableType(exprType))
                {
                    invalidMethod = "OrderBy";
                    return true;
                }

                return false;
            }
            else
            {
                var exprType = semanticModel.GetTypeInfo(expression, cancellationToken).Type;
                if (AnalyzerHelpers.IsOrderedQueryableType(exprType))
                {
                    invalidMethod = "OrderBy";
                    return true;
                }

                return false;
            }
        }
    }
}
