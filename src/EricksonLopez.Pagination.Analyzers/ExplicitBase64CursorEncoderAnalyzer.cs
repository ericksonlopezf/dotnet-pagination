// Copyright © Erickson Lopez. MIT License.
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EricksonLopez.Pagination.Analyzers;

/// <summary>
/// Provides a diagnostic analyzer that warns when <c>Base64CursorEncoder</c> or <c>HmacCursorEncoder.DevelopmentDefault</c> is explicitly instantiated or referenced.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExplicitBase64CursorEncoderAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for explicit insecure cursor encoder usages.
    /// </summary>
    public const string DiagnosticId = "PAG008";

    private static readonly LocalizableString Title = "Explicit Use of Insecure Cursor Encoder";
    private static readonly LocalizableString MessageFormat = "Explicit use of {0} is insecure and vulnerable to cursor tampering. Use HmacCursorEncoder with a secret key instead.";
    private static readonly LocalizableString Description = "Base64 cursor encoding and DevelopmentDefault HMAC keys are vulnerable to tampering and manipulation. Configure HmacCursorEncoder with a secret key for tamper-resistant cursors.";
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

        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeTypeOf, OperationKind.TypeOf);
        context.RegisterOperationAction(AnalyzePropertyReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(AnalyzeDefaultValue, OperationKind.DefaultValue);
        context.RegisterOperationAction(AnalyzeIsType, OperationKind.IsType);
        context.RegisterOperationAction(AnalyzeConversion, OperationKind.Conversion);
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var objectCreation = (IObjectCreationOperation)context.Operation;

        if (AnalyzerHelpers.IsBase64CursorEncoderType(objectCreation.Type) ||
            ContainsBase64CursorEncoderTypeArg(objectCreation.Type))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, objectCreation.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static void AnalyzeTypeOf(OperationAnalysisContext context)
    {
        var typeOfOperation = (ITypeOfOperation)context.Operation;

        if (AnalyzerHelpers.IsBase64CursorEncoderType(typeOfOperation.TypeOperand) ||
            ContainsBase64CursorEncoderTypeArg(typeOfOperation.TypeOperand))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, typeOfOperation.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;

        if (invocation.TargetMethod.TypeArguments.Any(static t =>
                AnalyzerHelpers.IsBase64CursorEncoderType(t) || ContainsBase64CursorEncoderTypeArg(t)))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        var propertyReference = (IPropertyReferenceOperation)context.Operation;

        if (AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(propertyReference.Property))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, propertyReference.Syntax.GetLocation(), "HmacCursorEncoder.DevelopmentDefault"));
        }
    }

    private static void AnalyzeDefaultValue(OperationAnalysisContext context)
    {
        var defaultValue = (IDefaultValueOperation)context.Operation;

        if (AnalyzerHelpers.IsBase64CursorEncoderType(defaultValue.Type))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, defaultValue.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static void AnalyzeIsType(OperationAnalysisContext context)
    {
        var isType = (IIsTypeOperation)context.Operation;

        if (AnalyzerHelpers.IsBase64CursorEncoderType(isType.TypeOperand))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, isType.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static void AnalyzeConversion(OperationAnalysisContext context)
    {
        var conversion = (IConversionOperation)context.Operation;

        if (!conversion.IsImplicit &&
            AnalyzerHelpers.IsBase64CursorEncoderType(conversion.Type))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, conversion.Syntax.GetLocation(), "Base64CursorEncoder"));
        }
    }

    private static bool ContainsBase64CursorEncoderTypeArg(ITypeSymbol? typeSymbol)
    {
        if (typeSymbol is not INamedTypeSymbol named || !named.IsGenericType)
            return false;

        foreach (var typeArg in named.TypeArguments)
        {
            if (AnalyzerHelpers.IsBase64CursorEncoderType(typeArg) || ContainsBase64CursorEncoderTypeArg(typeArg))
                return true;
        }

        return false;
    }
}
