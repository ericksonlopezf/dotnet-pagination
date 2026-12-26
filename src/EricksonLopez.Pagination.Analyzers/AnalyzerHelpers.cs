// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EricksonLopez.Pagination.Analyzers;

internal static class AnalyzerHelpers
{
    internal const string PaginationNamespacePrefix = "EricksonLopez.Pagination";

    public static bool IsPaginationNamespace(INamespaceSymbol? ns)
    {
        if (ns is null || ns.IsGlobalNamespace)
        {
            return false;
        }

        var display = ns.ToDisplayString();
        return display == PaginationNamespacePrefix ||
               display.StartsWith(PaginationNamespacePrefix + ".", StringComparison.Ordinal);
    }

    public static bool IsPaginationMethod(IMethodSymbol? symbol)
    {
        return symbol is not null && IsPaginationNamespace(symbol.ContainingType?.ContainingNamespace);
    }

    public static bool IsKeysetBuilderType(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        return type.Name is "KeysetBuilder" or "DapperKeysetBuilder" &&
               (IsPaginationNamespace(type.ContainingNamespace) || type.Name == "KeysetBuilder");
    }

    public static bool IsCursorEncoderInterface(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (type.Name == "ICursorEncoder" && IsPaginationNamespace(type.ContainingNamespace))
        {
            return true;
        }

        foreach (var iface in type.AllInterfaces)
        {
            if (iface.Name == "ICursorEncoder" && IsPaginationNamespace(iface.ContainingNamespace))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsBase64CursorEncoderType(ITypeSymbol? typeSymbol)
    {
        return typeSymbol is INamedTypeSymbol namedType &&
               namedType.Name == "Base64CursorEncoder" &&
               namedType.ContainingNamespace.ToDisplayString() == PaginationNamespacePrefix;
    }

    public static bool IsHmacDevelopmentDefaultProperty(ISymbol? symbol)
    {
        return symbol is IPropertySymbol prop &&
               prop.Name == "DevelopmentDefault" &&
               prop.ContainingType.Name == "HmacCursorEncoder" &&
               prop.ContainingType.ContainingNamespace.ToDisplayString() == PaginationNamespacePrefix;
    }

    public static bool IsOrderedQueryableType(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (type.Name is "IOrderedQueryable" or "IOrderedMongoQueryable")
        {
            return true;
        }

        foreach (var iface in type.AllInterfaces)
        {
            if (iface.Name is "IOrderedQueryable" or "IOrderedMongoQueryable")
            {
                return true;
            }
        }

        return false;
    }

    public static SyntaxNode? FindEnclosingExecutableRoot(SyntaxNode node)
    {
        var current = node.Parent;
        while (current is not null)
        {
            switch (current)
            {
                case MethodDeclarationSyntax:
                case LocalFunctionStatementSyntax:
                case AnonymousFunctionExpressionSyntax:
                case AccessorDeclarationSyntax:
                case ConstructorDeclarationSyntax:
                case CompilationUnitSyntax:
                    return current;
            }

            current = current.Parent;
        }

        return null;
    }

    public static ExpressionSyntax? FindLatestAssignedExpressionBefore(
        ILocalSymbol localSymbol,
        int beforeSpanStart,
        SyntaxNode invocationSite,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var root = FindEnclosingExecutableRoot(invocationSite);
        if (root is null)
        {
            return null;
        }

        ExpressionSyntax? latest = null;
        int latestPos = -1;

        foreach (var syntaxRef in localSymbol.DeclaringSyntaxReferences)
        {
            var declSyntax = syntaxRef.GetSyntax(cancellationToken);
            if (declSyntax is VariableDeclaratorSyntax declarator &&
                declarator.Initializer is not null &&
                declarator.Span.End <= beforeSpanStart &&
                declarator.SpanStart > latestPos)
            {
                latest = declarator.Initializer.Value;
                latestPos = declarator.SpanStart;
            }
        }

        foreach (var assignment in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if (assignment.Span.End > beforeSpanStart || assignment.SpanStart <= latestPos)
            {
                continue;
            }

            if (assignment.Left is IdentifierNameSyntax leftId &&
                SymbolEqualityComparer.Default.Equals(
                    semanticModel.GetSymbolInfo(leftId, cancellationToken).Symbol,
                    localSymbol) &&
                !IsInsideConditionalBranchRelativeTo(assignment, invocationSite))
            {
                latest = assignment.Right;
                latestPos = assignment.SpanStart;
            }
        }

        return latest;
    }

    public static (ExpressionSyntax IfBranch, ExpressionSyntax ElseBranch)? FindLatestIfElseAssignmentBefore(
        ILocalSymbol localSymbol,
        int beforeSpanStart,
        int afterPos,
        SyntaxNode invocationSite,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var root = FindEnclosingExecutableRoot(invocationSite);
        if (root is null)
        {
            return null;
        }

        (ExpressionSyntax IfBranch, ExpressionSyntax ElseBranch)? result = null;
        int bestPos = afterPos;

        foreach (var ifStmt in root.DescendantNodes().OfType<IfStatementSyntax>())
        {
            if (ifStmt.SpanStart <= bestPos || ifStmt.Span.End >= beforeSpanStart || ifStmt.Else is null)
            {
                continue;
            }

            if (IsInsideConditionalBranchRelativeTo(ifStmt, invocationSite))
            {
                continue;
            }

            var ifAssign = FindLastAssignmentInBlock(ifStmt.Statement, localSymbol, semanticModel, cancellationToken);
            var elseAssign = FindLastAssignmentInBlock(ifStmt.Else.Statement, localSymbol, semanticModel, cancellationToken);
            if (ifAssign is not null && elseAssign is not null)
            {
                result = (ifAssign, elseAssign);
                bestPos = ifStmt.SpanStart;
            }
        }

        return result;
    }

    private static ExpressionSyntax? FindLastAssignmentInBlock(
        StatementSyntax statement,
        ILocalSymbol localSymbol,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        ExpressionSyntax? latest = null;
        int latestPos = -1;

        foreach (var assignment in statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>())
        {
            if (assignment.SpanStart > latestPos &&
                assignment.Left is IdentifierNameSyntax leftId &&
                SymbolEqualityComparer.Default.Equals(
                    semanticModel.GetSymbolInfo(leftId, cancellationToken).Symbol,
                    localSymbol))
            {
                latest = assignment.Right;
                latestPos = assignment.SpanStart;
            }
        }

        return latest;
    }

    private static bool IsInsideConditionalBranchRelativeTo(SyntaxNode assignment, SyntaxNode targetSite)
    {
        var targetAncestors = new HashSet<SyntaxNode>();
        for (var n = targetSite.Parent; n is not null; n = n.Parent)
        {
            targetAncestors.Add(n);
        }

        for (var n = assignment.Parent; n is not null; n = n.Parent)
        {
            if (targetAncestors.Contains(n))
            {
                break;
            }

            if (n is IfStatementSyntax or ElseClauseSyntax or SwitchStatementSyntax or SwitchSectionSyntax or ConditionalExpressionSyntax or CatchClauseSyntax)
            {
                return true;
            }
        }

        return false;
    }
}
