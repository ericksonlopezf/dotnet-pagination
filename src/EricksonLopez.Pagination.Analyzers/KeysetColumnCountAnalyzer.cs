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
/// Provides a diagnostic analyzer that warns when a KeysetBuilder chain contains more than 5 column registrations.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class KeysetColumnCountAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for excessive keyset column count warnings.
    /// </summary>
    public const string DiagnosticId = "PAG007";

    private const string Category = "Performance";

    /// <summary>
    /// Represents the maximum recommended number of keyset columns before a warning is emitted.
    /// </summary>
    public const int MaxRecommendedColumns = 5;

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "KeysetBuilder has too many columns",
        messageFormat: "KeysetBuilder has {0} column registrations. Keyset pagination with more than " +
                       MaxRecommendedColumns + " columns generates complex SQL predicates that may cause " +
                       "query plan degradation. Consider a composite tie-breaker column instead.",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description:
            "A keyset with N columns produces a WHERE clause of size O(2^N) on databases that do not " +
            "support row-value syntax (SQL Server, old MySQL). Beyond 5 columns, the generated SQL is " +
            "optimizer-hostile. Use a single composite tie-breaker (e.g., a UUID primary key as the " +
            "last column) rather than adding more natural-sort columns. Suppress with " +
            "#pragma warning disable PAG007 if intentional.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/docs/adr/0003-keyset-pagination-priority.md");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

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

        if (!IsKeysetChainCall(invocation, context.SemanticModel, context.CancellationToken))
            return;

        // Only report on the outermost call in the chain so multi-step chains
        // (e.g., .Ascending(...).WithTenant(...).ToCursorPagedListAsync()) never emit duplicates.
        if (IsContinuedByOuterKeysetCall(invocation, context.SemanticModel, context.CancellationToken))
            return;

        if (!IsTerminalOrBuilderCall(invocation, context.SemanticModel, context.CancellationToken))
            return;

        int columnCount = 0;
        bool foundKeysetCall = false;
        CountChainColumns(
            invocation,
            context.SemanticModel,
            invocation.SpanStart,
            new HashSet<SyntaxNode>(),
            0,
            ref columnCount,
            ref foundKeysetCall,
            context.CancellationToken);

        if (!foundKeysetCall || columnCount <= MaxRecommendedColumns)
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation(), columnCount));
    }

    private static bool IsTerminalOrBuilderCall(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var memberAccess = (MemberAccessExpressionSyntax)invocation.Expression;
        var name = memberAccess.Name.Identifier.Text;

        if (name is "Ascending" or "Descending")
        {
            // Only treat Ascending/Descending as terminal if the builder isn't assigned/reassigned to a local
            // or continued later; if assigned/reassigned, wait for the terminal call if one exists,
            // or report here only if the chain isn't continued by an outer call.
            return invocation.Parent is not (EqualsValueClauseSyntax or AssignmentExpressionSyntax);
        }

        var symbol = semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
        return symbol is null || AnalyzerHelpers.IsPaginationMethod(symbol);
    }

    private static bool IsContinuedByOuterKeysetCall(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (invocation.Parent is MemberAccessExpressionSyntax parentMember &&
            parentMember.Expression == invocation &&
            parentMember.Parent is InvocationExpressionSyntax parentInvocation)
        {
            return IsKeysetChainCall(parentInvocation, semanticModel, cancellationToken);
        }

        return false;
    }

    private static bool IsKeysetChainCall(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
            return false;

        var symbol = semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
        if (symbol is not null)
        {
            if (!AnalyzerHelpers.IsPaginationMethod(symbol))
                return false;

            if (AnalyzerHelpers.IsKeysetBuilderType(symbol.ContainingType) ||
                AnalyzerHelpers.IsKeysetBuilderType(symbol.ReturnType))
                return true;

            return false;
        }

        var name = memberAccess.Name.Identifier.Text;
        return name is "Ascending" or "Descending" or "Keyset" or "WithTenant" or "SortBy" or
            "ToCursorPagedListAsync" or "ToCursorPagedList" or "AsKeysetStreamAsync" or "PartitionByKeysetAsync";
    }

    private static void CountChainColumns(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        int siteSpanStart,
        HashSet<SyntaxNode> visited,
        int depth,
        ref int columnCount,
        ref bool foundKeysetCall,
        CancellationToken cancellationToken)
    {
        if (depth > 20)
            return;

        ExpressionSyntax? current = expression;
        while (current is not null)
        {
            if (!visited.Add(current))
                return;

            if (current is InvocationExpressionSyntax inv &&
                inv.Expression is MemberAccessExpressionSyntax memberAccess)
            {
                var symbol = semanticModel.GetSymbolInfo(inv, cancellationToken).Symbol as IMethodSymbol;
                var methodName = memberAccess.Name.Identifier.Text;

                if (methodName is "Ascending" or "Descending")
                {
                    if (symbol is null || AnalyzerHelpers.IsPaginationMethod(symbol))
                    {
                        columnCount++;
                    }
                }
                else if (methodName == "Keyset")
                {
                    if (symbol is null || AnalyzerHelpers.IsPaginationMethod(symbol))
                    {
                        foundKeysetCall = true;
                        break;
                    }
                }

                current = memberAccess.Expression;
            }
            else if (current is MemberAccessExpressionSyntax member)
            {
                current = member.Expression;
            }
            else if (current is IdentifierNameSyntax identifierName)
            {
                var symbol = semanticModel.GetSymbolInfo(identifierName, cancellationToken).Symbol;
                if (symbol is ILocalSymbol localSymbol)
                {
                    var assigned = AnalyzerHelpers.FindLatestAssignedExpressionBefore(
                        localSymbol,
                        siteSpanStart,
                        identifierName,
                        semanticModel,
                        cancellationToken);

                    if (assigned is not null)
                    {
                        CountChainColumns(assigned, semanticModel, assigned.SpanStart, visited, depth + 1, ref columnCount, ref foundKeysetCall, cancellationToken);
                    }
                }
                break;
            }
            else
            {
                break;
            }
        }
    }
}
