// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EricksonLopez.Pagination.Analyzers;

/// <summary>
/// Provides a diagnostic analyzer that recommends installing the source generators package for Native AOT and trimming scenarios.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SourceGeneratorRecommendationAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Represents the diagnostic identifier for source generator installation recommendations.
    /// </summary>
    public const string DiagnosticId = "PAG005";
    private const string Category = "Performance";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Consider using EricksonLopez.Pagination.SourceGenerators",
        "Cursor pagination methods rely on reflection if the EricksonLopez.Pagination.SourceGenerators package is not installed. Install the package to enable AOT support and zero-allocation decoders.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "Source generators generate optimized cursor decoders at compile time, eliminating runtime reflection and making the code compatible with NativeAOT.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.Analyzers/README.md#pag005");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationContext =>
        {
            var generatedRegistry = compilationContext.Compilation.GetTypeByMetadataName("EricksonLopez.Pagination.Generated.CursorDecoderRegistryFactory");
            var legacyGeneratedType = compilationContext.Compilation.GetTypeByMetadataName("EricksonLopez.Pagination.Generated.CursorDecoderServiceCollectionExtensions");
            if (generatedRegistry is not null || legacyGeneratedType is not null)
                return;

            if (!IsAotOrTrimmingEnabled(compilationContext.Options.AnalyzerConfigOptionsProvider.GlobalOptions))
                return;

            compilationContext.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        });
    }

    private static bool IsAotOrTrimmingEnabled(AnalyzerConfigOptions globalOptions)
    {
        return IsTrueProperty(globalOptions, "build_property.PublishAot") ||
               IsTrueProperty(globalOptions, "build_property.PublishTrimmed") ||
               IsTrueProperty(globalOptions, "build_property.IsAotCompatible") ||
               IsTrueProperty(globalOptions, "build_property.EnableAotAnalyzer");
    }

    private static bool IsTrueProperty(AnalyzerConfigOptions options, string key)
    {
        return options.TryGetValue(key, out var value) &&
               string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
            return;

        var methodName = memberAccess.Name.Identifier.Text;
        if (methodName is not ("ToCursorPagedListAsync" or "ToCursorPagedList"))
            return;

        var methodSymbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (!AnalyzerHelpers.IsPaginationMethod(methodSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, memberAccess.Name.GetLocation()));
    }
}
