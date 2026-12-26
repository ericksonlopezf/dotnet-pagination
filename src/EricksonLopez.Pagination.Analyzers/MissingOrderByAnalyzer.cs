// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EricksonLopez.Pagination.Analyzers;

/// <summary>
/// Provides a diagnostic analyzer that warns when an <see cref="IQueryable{T}"/> is not ordered before invoking pagination methods.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class MissingOrderByAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for missing ordering before offset pagination.
    /// </summary>
    public const string DiagnosticId = "PAG002";

    /// <summary>
    /// Represents the diagnostic identifier for unexpected pre-ordering before cursor pagination.
    /// </summary>
    public const string CursorDiagnosticId = "PAG003";

    private const string Category = "Usage";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Missing OrderBy before ToPagedListAsync",
        "The method 'ToPagedListAsync' requires the IQueryable to be ordered. Ensure 'OrderBy' or 'OrderByDescending' is called before.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Pagination methods require an ordered queryable to guarantee deterministic results. Any property used for implicit ordering must exist and have a public getter. If ordered via an external method, suppress with #pragma warning disable PAG002.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.Analyzers/README.md#pag002");

    private static readonly DiagnosticDescriptor CursorRule = new(
        CursorDiagnosticId,
        "Unexpected OrderBy before ToCursorPagedListAsync",
        "The method 'ToCursorPagedListAsync' applies its own ordering internally. Do not call 'OrderBy' or 'OrderByDescending' before calling it.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Cursor pagination manages ordering internally and pre-ordering the queryable may cause SQL translation issues. If intentional, suppress with #pragma warning disable PAG003.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.Analyzers/README.md#pag003");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule, CursorRule);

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
        if (methodName is not ("ToPagedListAsync" or "ToPagedListDeferredAsync" or "ToCursorPagedListAsync" or "ToCursorPagedList"))
            return;

        var typeInfo = context.SemanticModel.GetTypeInfo(memberAccess.Expression, context.CancellationToken);
        var type = typeInfo.Type;
        if (type is null)
            return;

        bool isKeysetBuilder = AnalyzerHelpers.IsKeysetBuilderType(type);
        bool isCursorMethod = methodName is "ToCursorPagedListAsync" or "ToCursorPagedList";

        // KeysetBuilder manages its own keyset ordering; ToCursorPagedListAsync on KeysetBuilder is valid.
        if (isKeysetBuilder)
            return;

        var methodSymbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (methodSymbol is not null && !AnalyzerHelpers.IsPaginationMethod(methodSymbol))
            return;

        var enumerableType = context.SemanticModel.Compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        bool isQueryable = type.TypeKind == TypeKind.Dynamic ||
            (enumerableType is not null &&
             type.SpecialType != SpecialType.System_String &&
             ((type is INamedTypeSymbol namedType && namedType.IsGenericType && SymbolEqualityComparer.Default.Equals(namedType.OriginalDefinition, enumerableType)) ||
              type.AllInterfaces.Any(i => i.IsGenericType && SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, enumerableType))));

        if (!isQueryable)
            return;

        var hasImplicitSort = invocation.ArgumentList.Arguments.Any(arg =>
        {
            var argType = context.SemanticModel.GetTypeInfo(arg.Expression, context.CancellationToken).Type;
            return argType is not null && (argType.SpecialType == SpecialType.System_String || argType.Name == "SortParameters");
        });

        if (hasImplicitSort)
            return;

        bool isOrdered = AnalyzerHelpers.IsOrderedQueryableType(type);

        if (!isOrdered)
        {
            isOrdered = HasOrderMethodInChain(
                memberAccess.Expression,
                context.SemanticModel,
                invocation.SpanStart,
                context.CancellationToken);
        }

        if (isCursorMethod)
        {
            if (isOrdered)
            {
                context.ReportDiagnostic(Diagnostic.Create(CursorRule, memberAccess.Name.GetLocation()));
            }
        }
        else if (!isOrdered)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, memberAccess.Name.GetLocation()));
        }
    }

    private static bool HasOrderMethodInChain(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        int siteSpanStart,
        CancellationToken cancellationToken)
    {
        return HasOrderMethodInChain(expression, semanticModel, siteSpanStart, new HashSet<SyntaxNode>(), 0, cancellationToken);
    }

    private static bool HasOrderMethodInChain(
        ExpressionSyntax expression,
        SemanticModel semanticModel,
        int siteSpanStart,
        HashSet<SyntaxNode> visited,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > 20)
            return false;

        while (true)
        {
            if (!visited.Add(expression))
                return false;

            var exprType = semanticModel.GetTypeInfo(expression, cancellationToken).Type;
            if (AnalyzerHelpers.IsOrderedQueryableType(exprType) || AnalyzerHelpers.IsKeysetBuilderType(exprType))
                return true;

            if (expression is InvocationExpressionSyntax invocation &&
                invocation.Expression is MemberAccessExpressionSyntax memberAccess)
            {
                var symbol = semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
                var name = memberAccess.Name.Identifier.Text;
                if (name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "ApplySort" or "Ascending" or "Descending" or "Keyset" or "SortBy")
                {
                    return true;
                }

                // Handle static extension invocation style: StaticHelper.Where(q, ...)
                if (symbol is { IsStatic: true, IsExtensionMethod: true } &&
                    semanticModel.GetSymbolInfo(memberAccess.Expression, cancellationToken).Symbol is INamedTypeSymbol)
                {
                    expression = invocation.ArgumentList.Arguments[0].Expression;
                    continue;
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

                    int afterPos = latest?.SpanStart ?? -1;
                    var ifElse = AnalyzerHelpers.FindLatestIfElseAssignmentBefore(
                        localSymbol,
                        siteSpanStart,
                        afterPos,
                        identifierName,
                        semanticModel,
                        cancellationToken);

                    if (ifElse is not null)
                    {
                        return HasOrderMethodInChain(ifElse.Value.IfBranch, semanticModel, ifElse.Value.IfBranch.SpanStart, visited, depth + 1, cancellationToken) &&
                               HasOrderMethodInChain(ifElse.Value.ElseBranch, semanticModel, ifElse.Value.ElseBranch.SpanStart, visited, depth + 1, cancellationToken);
                    }

                    if (latest is not null)
                    {
                        return HasOrderMethodInChain(latest, semanticModel, latest.SpanStart, visited, depth + 1, cancellationToken);
                    }
                }
                return false;
            }
            else
            {
                return false;
            }
        }
    }
}
