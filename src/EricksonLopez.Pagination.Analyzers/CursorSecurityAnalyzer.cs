// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EricksonLopez.Pagination.Analyzers;

/// <summary>
/// Provides a diagnostic analyzer that warns about the use of insecure or unconfigured cursor encoders.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class CursorSecurityAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for insecure default cursor encoder usages.
    /// </summary>
    public const string DiagnosticId = "PAG006";

    private static readonly LocalizableString Title = "Insecure Default Cursor Encoder";
    private static readonly LocalizableString MessageFormat = "Ensure a secure ICursorEncoder (like HmacCursorEncoder) is configured. Base64CursorEncoder is insecure and can allow cursor tampering.";
    private static readonly LocalizableString Description = "By default, cursor pagination uses an insecure Base64 encoder. You must explicitly configure HmacCursorEncoder to prevent cursor tampering.";
    private const string Category = "Security";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: Description,
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/SECURITY.md#known-security-boundaries");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var methodName = invocation.TargetMethod.Name;

        if (methodName is not ("ToCursorPagedListAsync" or "ToCursorPagedList"))
            return;

        if (!AnalyzerHelpers.IsPaginationMethod(invocation.TargetMethod))
            return;

        if (HasExplicitSecureCursorEncoder(invocation, context.CancellationToken))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.Syntax.GetLocation()));
    }

    private static bool HasExplicitSecureCursorEncoder(IInvocationOperation invocation, CancellationToken cancellationToken)
    {
        if (HasSecureEncoderArgument(invocation.Arguments))
            return true;

        // Check receiver chain for Keyset(..., cursorEncoder: ...) or WithCursorEncoder(...)
        var receiverOp = invocation.Instance;
        if (receiverOp is null && invocation.TargetMethod.IsExtensionMethod)
        {
            receiverOp = invocation.Arguments[0].Value;
        }

        if (receiverOp is null || !AnalyzerHelpers.IsKeysetBuilderType(receiverOp.Type))
            return false;

        return HasSecureEncoderInKeysetChain(receiverOp, invocation.SemanticModel, invocation.Syntax.SpanStart, new HashSet<SyntaxNode>(), 0, cancellationToken);
    }

    private static bool HasSecureEncoderArgument(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var arg in arguments)
        {
            if (arg.Parameter is null || !AnalyzerHelpers.IsCursorEncoderInterface(arg.Parameter.Type))
                continue;

            if (IsSecureEncoderOperation(arg.Value))
                return true;
        }

        return false;
    }

    private static bool IsSecureEncoderOperation(IOperation? value)
    {
        while (value is IConversionOperation conv)
        {
            value = conv.Operand;
        }

        if (value is null)
            return false;

        if (value is IDefaultValueOperation or ILiteralOperation)
            return false;

        if (value.ConstantValue.HasValue && value.ConstantValue.Value is null)
            return false;

        if (value is IObjectCreationOperation objCreation && AnalyzerHelpers.IsBase64CursorEncoderType(objCreation.Type))
            return false;

        if (AnalyzerHelpers.IsBase64CursorEncoderType(value.Type))
            return false;

        if (value is IPropertyReferenceOperation propRef && AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(propRef.Property))
            return false;

        return true;
    }

    private static bool HasSecureEncoderInKeysetChain(
        IOperation operation,
        SemanticModel? semanticModel,
        int siteSpanStart,
        HashSet<SyntaxNode> visited,
        int depth,
        CancellationToken cancellationToken)
    {
        if (depth > 20)
            return false;

        var current = operation;
        while (current is not null)
        {
            if (current is IConversionOperation conv)
            {
                current = conv.Operand;
                continue;
            }

            if (!visited.Add(current.Syntax))
                return false;

            if (current is IInvocationOperation inv)
            {
                if (inv.TargetMethod.Name is "Keyset" or "WithCursorEncoder" && HasSecureEncoderArgument(inv.Arguments))
                    return true;

                current = inv.Instance ?? (inv.TargetMethod.IsExtensionMethod ? inv.Arguments[0].Value : null);
            }
            else if (current is IObjectCreationOperation obj && AnalyzerHelpers.IsKeysetBuilderType(obj.Type))
            {
                return HasSecureEncoderArgument(obj.Arguments);
            }
            else if (current is ILocalReferenceOperation localRef && semanticModel is not null)
            {
                var assignedExpr = AnalyzerHelpers.FindLatestAssignedExpressionBefore(
                    localRef.Local,
                    siteSpanStart,
                    localRef.Syntax,
                    semanticModel,
                    cancellationToken);

                if (assignedExpr is null)
                    return false;

                var assignedOp = semanticModel.GetOperation(assignedExpr, cancellationToken);
                if (assignedOp is null)
                    return false;

                return HasSecureEncoderInKeysetChain(assignedOp, semanticModel, assignedExpr.SpanStart, visited, depth + 1, cancellationToken);
            }
            else
            {
                return false;
            }
        }

        return false;
    }
}
