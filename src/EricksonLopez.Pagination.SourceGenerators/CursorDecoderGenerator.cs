// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace EricksonLopez.Pagination.SourceGenerators;

/// <summary>
/// Generates AOT-compatible cursor decoding registries by analyzing cursor pagination invocations.
/// </summary>
[Generator(LanguageNames.CSharp)]
public class CursorDecoderGenerator : IIncrementalGenerator
{
    private const string GeneratorVersion = "3.0.0";

    private enum CursorDecoderKind
    {
        HandledPrimitive = 0,
        Enum = 1,
        ParseWithFormatProvider = 2,
        TryParseWithFormatProvider = 3,
        ParseStringOnly = 4,
        Unsupported = 5
    }

    private readonly struct DiagnosticLocationModel : IEquatable<DiagnosticLocationModel>
    {
        public DiagnosticLocationModel(
            string filePath,
            int startOffset,
            int length,
            int startLine,
            int startChar,
            int endLine,
            int endChar)
        {
            FilePath = filePath;
            StartOffset = startOffset;
            Length = length;
            StartLine = startLine;
            StartChar = startChar;
            EndLine = endLine;
            EndChar = endChar;
        }

        public string FilePath { get; }
        public int StartOffset { get; }
        public int Length { get; }
        public int StartLine { get; }
        public int StartChar { get; }
        public int EndLine { get; }
        public int EndChar { get; }

        public Location ToLocation()
        {
            var span = new TextSpan(StartOffset, Length);
            var lineSpan = new LinePositionSpan(
                new LinePosition(StartLine, StartChar),
                new LinePosition(EndLine, EndChar));
            return Location.Create(FilePath, span, lineSpan);
        }

        public bool Equals(DiagnosticLocationModel other) =>
            string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
            StartOffset == other.StartOffset &&
            Length == other.Length &&
            StartLine == other.StartLine &&
            StartChar == other.StartChar &&
            EndLine == other.EndLine &&
            EndChar == other.EndChar;

        public override bool Equals(object? obj) => obj is DiagnosticLocationModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 31) + StartOffset;
                hash = (hash * 31) + Length;
                hash = (hash * 31) + StartLine;
                hash = (hash * 31) + StartChar;
                hash = (hash * 31) + EndLine;
                hash = (hash * 31) + EndChar;
                return hash;
            }
        }
    }

    private readonly struct CursorKeyTypeModel : IEquatable<CursorKeyTypeModel>
    {
        public CursorKeyTypeModel(
            string fullyQualifiedTypeName,
            string shortTypeName,
            CursorDecoderKind kind,
            DiagnosticLocationModel? diagnosticLocation)
        {
            FullyQualifiedTypeName = fullyQualifiedTypeName;
            ShortTypeName = shortTypeName;
            Kind = kind;
            DiagnosticLocation = diagnosticLocation;
        }

        public string FullyQualifiedTypeName { get; }
        public string ShortTypeName { get; }
        public CursorDecoderKind Kind { get; }
        public DiagnosticLocationModel? DiagnosticLocation { get; }

        public bool Equals(CursorKeyTypeModel other) =>
            string.Equals(FullyQualifiedTypeName, other.FullyQualifiedTypeName, StringComparison.Ordinal) &&
            string.Equals(ShortTypeName, other.ShortTypeName, StringComparison.Ordinal) &&
            Kind == other.Kind &&
            Nullable.Equals(DiagnosticLocation, other.DiagnosticLocation);

        public override bool Equals(object? obj) => obj is CursorKeyTypeModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(FullyQualifiedTypeName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ShortTypeName);
                hash = (hash * 31) + (int)Kind;
                hash = (hash * 31) + (DiagnosticLocation?.GetHashCode() ?? 0);
                return hash;
            }
        }
    }

    private static readonly DiagnosticDescriptor UnsupportedKeyTypeRule = new(
        id: "PAG001",
        title: "Unsupported Cursor Key Type",
        messageFormat: "The type '{0}' cannot be automatically decoded by the source generator. It must implement IParsable or have a valid Parse/TryParse method.",
        category: "Pagination",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.SourceGenerators/README.md#pag001");

    /// <summary>
    /// Initializes the incremental source generator.
    /// </summary>
    /// <param name="context">The context used to register syntax providers and output source files.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var invocations = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => IsCandidateInvocation(s),
                transform: static (ctx, ct) => ExtractCursorKeyModel(ctx, ct))
            .Where(static m => m.HasValue)
            .Select(static (m, _) => m!.Value)
            .Collect()
            .Select(static (items, _) => DeduplicateAndSort(items));

        context.RegisterSourceOutput(invocations, static (spc, items) => EmitRegistrySource(spc, items));
    }

    private static bool IsCandidateInvocation(SyntaxNode node)
    {
        if (node is not InvocationExpressionSyntax inv || inv.Expression is not MemberAccessExpressionSyntax member)
            return false;

        var name = member.Name.Identifier.Text;
        return name is "ToCursorPagedListAsync" or "ToCursorPagedList"
            or "DecodeAfter" or "DecodeBefore"
            or "DecodeAfterAsync" or "DecodeBeforeAsync"
            or "DecodeAfterReference" or "DecodeBeforeReference"
            or "DecodeAfterReferenceAsync" or "DecodeBeforeReferenceAsync"
            or "AsKeysetStreamAsync" or "PartitionByKeysetAsync"
            or "Ascending" or "Descending";
    }

    private static EquatableArray<CursorKeyTypeModel> DeduplicateAndSort(ImmutableArray<CursorKeyTypeModel> items)
    {
        if (items.IsDefaultOrEmpty)
            return EquatableArray<CursorKeyTypeModel>.Empty;

        var seen = new Dictionary<string, CursorKeyTypeModel>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Kind == CursorDecoderKind.HandledPrimitive)
                continue;

            if (!seen.ContainsKey(item.FullyQualifiedTypeName))
            {
                seen.Add(item.FullyQualifiedTypeName, item);
            }
        }

        if (seen.Count == 0)
            return EquatableArray<CursorKeyTypeModel>.Empty;

        var list = seen.Values.ToList();
        list.Sort(static (a, b) => string.Compare(a.FullyQualifiedTypeName, b.FullyQualifiedTypeName, StringComparison.Ordinal));
        return new EquatableArray<CursorKeyTypeModel>(list.ToImmutableArray());
    }

    private static void EmitRegistrySource(SourceProductionContext spc, EquatableArray<CursorKeyTypeModel> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("namespace EricksonLopez.Pagination.Generated");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// Provides compile-time generated, AOT-safe cursor decoder registrations discovered in the compilation.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    [global::System.CodeDom.Compiler.GeneratedCodeAttribute(\"EricksonLopez.Pagination.SourceGenerators\", \"{GeneratorVersion}\")]");
        sb.AppendLine("    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]");
        sb.AppendLine("    public static class CursorDecoderRegistryFactory");
        sb.AppendLine("    {");
        sb.AppendLine("        private static readonly global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry s_sharedRegistry = new global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry();");
        sb.AppendLine("        private static readonly object s_initLock = new object();");
        sb.AppendLine("        private static bool s_initialized;");
        sb.AppendLine();
        sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializerAttribute]");
        sb.AppendLine("        internal static void InitializeModule()");
        sb.AppendLine("        {");
        sb.AppendLine("            EnsureInitialized();");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>");
        sb.AppendLine("        /// Gets the thread-safe shared registry populated at module initialization time.");
        sb.AppendLine("        /// </summary>");
        sb.AppendLine("        public static global::EricksonLopez.Pagination.Abstractions.ICursorDecoderRegistry SharedRegistry");
        sb.AppendLine("        {");
        sb.AppendLine("            get");
        sb.AppendLine("            {");
        sb.AppendLine("                EnsureInitialized();");
        sb.AppendLine("                return s_sharedRegistry;");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        private static void EnsureInitialized()");
        sb.AppendLine("        {");
        sb.AppendLine("            if (global::System.Threading.Volatile.Read(ref s_initialized))");
        sb.AppendLine("                return;");
        sb.AppendLine("            lock (s_initLock)");
        sb.AppendLine("            {");
        sb.AppendLine("                if (!s_initialized)");
        sb.AppendLine("                {");
        sb.AppendLine("                    RegisterDecoders(s_sharedRegistry);");
        sb.AppendLine("                    global::System.Threading.Volatile.Write(ref s_initialized, true);");
        sb.AppendLine("                }");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>");
        sb.AppendLine("        /// Creates a new <see cref=\"global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry\"/> with all compile-time discovered cursor decoders.");
        sb.AppendLine("        /// </summary>");
        sb.AppendLine("        /// <returns>A new <see cref=\"global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry\"/> populated with all discovered cursor decoders.</returns>");
        sb.AppendLine("        public static global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry CreateRegistry()");
        sb.AppendLine("        {");
        sb.AppendLine("            var registry = new global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry();");
        sb.AppendLine("            RegisterDecoders(registry);");
        sb.AppendLine("            return registry;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        private static void RegisterDecoders(global::EricksonLopez.Pagination.InMemoryCursorDecoderRegistry registry)");
        sb.AppendLine("        {");

        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case CursorDecoderKind.Enum:
                    sb.AppendLine($"            registry.Register<{item.FullyQualifiedTypeName}>(static s => global::System.Enum.Parse<{item.FullyQualifiedTypeName}>(s, ignoreCase: true));");
                    break;

                case CursorDecoderKind.ParseWithFormatProvider:
                    sb.AppendLine($"            registry.Register<{item.FullyQualifiedTypeName}>(static s => {item.FullyQualifiedTypeName}.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture));");
                    break;

                case CursorDecoderKind.TryParseWithFormatProvider:
                    sb.AppendLine($"            registry.Register<{item.FullyQualifiedTypeName}>(static s =>");
                    sb.AppendLine("            {");
                    sb.AppendLine($"                if ({item.FullyQualifiedTypeName}.TryParse(s, global::System.Globalization.CultureInfo.InvariantCulture, out {item.FullyQualifiedTypeName} result))");
                    sb.AppendLine("                    return result;");
                    sb.AppendLine($"                throw new global::System.FormatException($\"Cannot parse '{{s}}' as {item.FullyQualifiedTypeName}\");");
                    sb.AppendLine("            });");
                    break;

                case CursorDecoderKind.ParseStringOnly:
                    sb.AppendLine($"            registry.Register<{item.FullyQualifiedTypeName}>(static s => {item.FullyQualifiedTypeName}.Parse(s));");
                    break;

                case CursorDecoderKind.Unsupported:
                    if (item.DiagnosticLocation is { } loc)
                    {
                        spc.ReportDiagnostic(Diagnostic.Create(UnsupportedKeyTypeRule, loc.ToLocation(), item.ShortTypeName));
                    }
                    break;
            }
        }

        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>");
        sb.AppendLine("        /// Registers all AOT-safe cursor decoders discovered at compile time into the DI container.");
        sb.AppendLine("        /// Call this from <c>Program.cs</c> when using Native AOT or trimming-enabled publishing.");
        sb.AppendLine("        /// </summary>");
        sb.AppendLine("        /// <param name=\"services\">The <see cref=\"global::Microsoft.Extensions.DependencyInjection.IServiceCollection\"/> to add the singleton registry registration to.</param>");
        sb.AppendLine("        /// <returns>The same <paramref name=\"services\"/> instance so that multiple registration calls can be chained.</returns>");
        sb.AppendLine("        public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddAotCursorDecoders(");
        sb.AppendLine("            this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<global::EricksonLopez.Pagination.Abstractions.ICursorDecoderRegistry>(services, SharedRegistry);");
        sb.AppendLine("            return services;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        spc.AddSource("CursorDecoderInitializer.g.cs", SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private static CursorKeyTypeModel? ExtractCursorKeyModel(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        var symbol = context.SemanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
        if (symbol is null)
            return null;

        var name = symbol.Name;
        var typeName = symbol.ContainingType.Name;
        var assemblyName = symbol.ContainingAssembly.Name;

        bool isPaginationMethod = false;

        if (name is "DecodeAfter" or "DecodeBefore"
            or "DecodeAfterAsync" or "DecodeBeforeAsync"
            or "DecodeAfterReference" or "DecodeBeforeReference"
            or "DecodeAfterReferenceAsync" or "DecodeBeforeReferenceAsync")
        {
            isPaginationMethod = assemblyName == "EricksonLopez.Pagination" &&
                                 typeName == "CursorPaginationParametersExtensions";
        }
        else if (symbol.IsExtensionMethod && (name is "ToCursorPagedListAsync" or "ToCursorPagedList" or "AsKeysetStreamAsync" or "PartitionByKeysetAsync"))
        {
            isPaginationMethod =
                (assemblyName == "EricksonLopez.Pagination" && typeName == "CursorPagedListExtensions") ||
                (assemblyName == "EricksonLopez.Pagination.Dapper" && typeName == "DbConnectionCursorExtensions") ||
                (assemblyName == "EricksonLopez.Pagination.EntityFrameworkCore" &&
                 typeName is "QueryableExtensions" or "KeysetStreamingExtensions" or "KeysetPartitioningExtensions") ||
                (assemblyName == "EricksonLopez.Pagination.LinqToDB" &&
                 typeName is "CursorPaginationLinqToDBExtensions" or "QueryableCursorProjectionExtensions") ||
                (assemblyName == "EricksonLopez.Pagination.MongoDB" &&
                 typeName is "MongoCursorPaginationExtensions" or "FindFluentPaginationExtensions" or "MongoObjectIdPaginationExtensions");
        }
        else if (name is "Ascending" or "Descending")
        {
            isPaginationMethod =
                (assemblyName is "EricksonLopez.Pagination.EntityFrameworkCore" or "EricksonLopez.Pagination.LinqToDB") &&
                typeName == "KeysetBuilder";
        }

        if (!isPaginationMethod)
            return null;

        var typeArgs = symbol.TypeArguments;
        ITypeSymbol? rawKeyType = typeArgs.Length switch
        {
            1 => typeArgs[0],
            2 => typeArgs[1],
            3 => typeArgs[2],
            _ => null
        };

        if (rawKeyType is null || rawKeyType.TypeKind is TypeKind.TypeParameter or TypeKind.Error)
            return null;

        // Unwrap Nullable<T>
        var keyType = UnwrapNullable(rawKeyType);
        if (keyType.TypeKind is TypeKind.TypeParameter or TypeKind.Error)
            return null;

        var nonNullableType = keyType.WithNullableAnnotation(NullableAnnotation.None);
        var fullName = nonNullableType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        if (IsHandledPrimitive(nonNullableType))
        {
            return new CursorKeyTypeModel(fullName, nonNullableType.Name, CursorDecoderKind.HandledPrimitive, null);
        }

        CursorDecoderKind kind;
        DiagnosticLocationModel? diagLocation = null;

        if (nonNullableType.TypeKind == TypeKind.Enum)
        {
            kind = CursorDecoderKind.Enum;
        }
        else if (ImplementsIParsable(nonNullableType) || HasParseWithFormatProvider(nonNullableType))
        {
            kind = CursorDecoderKind.ParseWithFormatProvider;
        }
        else if (HasTryParseWithFormatProvider(nonNullableType))
        {
            kind = CursorDecoderKind.TryParseWithFormatProvider;
        }
        else if (HasParseStringOnly(nonNullableType))
        {
            kind = CursorDecoderKind.ParseStringOnly;
        }
        else
        {
            kind = CursorDecoderKind.Unsupported;
            var loc = invocation.GetLocation();
            var mapped = loc.GetLineSpan();
            diagLocation = new DiagnosticLocationModel(
                loc.SourceTree?.FilePath ?? string.Empty,
                loc.SourceSpan.Start,
                loc.SourceSpan.Length,
                mapped.StartLinePosition.Line,
                mapped.StartLinePosition.Character,
                mapped.EndLinePosition.Line,
                mapped.EndLinePosition.Character);
        }

        return new CursorKeyTypeModel(fullName, nonNullableType.Name, kind, diagLocation);
    }

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named &&
            named.IsGenericType &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1)
        {
            return named.TypeArguments[0];
        }

        return type;
    }

    private static bool IsHandledPrimitive(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
            case SpecialType.System_String:
            case SpecialType.System_DateTime:
                return true;
        }

        var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return name is "global::System.Guid"
            or "global::System.DateTimeOffset"
            or "global::System.TimeSpan"
            or "global::System.DateOnly"
            or "global::System.TimeOnly";
    }

    private static bool HasTryParseWithFormatProvider(ITypeSymbol type)
    {
        return type.GetMembers("TryParse").OfType<IMethodSymbol>().Any(m =>
            m.IsStatic &&
            m.DeclaredAccessibility == Accessibility.Public &&
            m.ReturnType.SpecialType == SpecialType.System_Boolean &&
            m.Parameters.Length == 3 &&
            m.Parameters[0].Type.SpecialType == SpecialType.System_String &&
            m.Parameters[1].Type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() == "System.IFormatProvider" &&
            m.Parameters[2].RefKind == RefKind.Out);
    }

    private static bool HasParseWithFormatProvider(ITypeSymbol type)
    {
        return type.GetMembers("Parse").OfType<IMethodSymbol>().Any(m =>
            m.IsStatic &&
            m.DeclaredAccessibility == Accessibility.Public &&
            m.Parameters.Length == 2 &&
            m.Parameters[0].Type.SpecialType == SpecialType.System_String &&
            m.Parameters[1].Type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() == "System.IFormatProvider");
    }

    private static bool HasParseStringOnly(ITypeSymbol type)
    {
        return type.GetMembers("Parse").OfType<IMethodSymbol>().Any(m =>
            m.IsStatic &&
            m.DeclaredAccessibility == Accessibility.Public &&
            m.Parameters.Length == 1 &&
            m.Parameters[0].Type.SpecialType == SpecialType.System_String);
    }

    private static bool ImplementsIParsable(ITypeSymbol type)
    {
        return type.AllInterfaces.Any(static i =>
            i.ContainingNamespace.ToDisplayString() == "System" &&
            (i.Name == "IParsable" || i.Name == "ISpanParsable"));
    }
}
