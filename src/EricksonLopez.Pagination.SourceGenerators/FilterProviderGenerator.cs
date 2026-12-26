// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace EricksonLopez.Pagination.SourceGenerators;

/// <summary>
/// Generates strongly typed, AOT-safe filter provider implementations for types decorated with <c>[GenerateFilterProvider]</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public class FilterProviderGenerator : IIncrementalGenerator
{
    private const string GeneratorVersion = "3.0.0";
    private const string AttributeFullName = "EricksonLopez.Pagination.Abstractions.GenerateFilterProviderAttribute";
    private const string FilterableAttributeFullName = "EricksonLopez.Pagination.Abstractions.FilterableAttribute";
    private const string ShortAttributeName = "GenerateFilterProvider";
    private const int MaxPropertyDepth = 3;

    private enum FilterValueKind
    {
        String = 0,
        Boolean = 1,
        Char = 2,
        SByte = 3,
        Byte = 4,
        Int16 = 5,
        UInt16 = 6,
        Int32 = 7,
        UInt32 = 8,
        Int64 = 9,
        UInt64 = 10,
        Single = 11,
        Double = 12,
        Decimal = 13,
        Guid = 14,
        DateTime = 15,
        DateTimeOffset = 16,
        DateOnly = 17,
        TimeOnly = 18,
        TimeSpan = 19,
        Enum = 20
    }

    private readonly struct FilterPropertyModel : IEquatable<FilterPropertyModel>
    {
        public FilterPropertyModel(
            string accessPath,
            string lookupKey,
            bool isAlias,
            FilterValueKind valueKind,
            bool isNullableValueType,
            bool isReferenceType,
            string underlyingTypeFullName,
            bool isFlagsEnum,
            ulong flagsAllBits,
            bool enumUnderlyingSigned,
            bool isAllowed)
        {
            AccessPath = accessPath;
            LookupKey = lookupKey;
            IsAlias = isAlias;
            ValueKind = valueKind;
            IsNullableValueType = isNullableValueType;
            IsReferenceType = isReferenceType;
            UnderlyingTypeFullName = underlyingTypeFullName;
            IsFlagsEnum = isFlagsEnum;
            FlagsAllBits = flagsAllBits;
            EnumUnderlyingSigned = enumUnderlyingSigned;
            IsAllowed = isAllowed;
        }

        public string AccessPath { get; }
        public string LookupKey { get; }
        public bool IsAlias { get; }
        public FilterValueKind ValueKind { get; }
        public bool IsNullableValueType { get; }
        public bool IsReferenceType { get; }
        public string UnderlyingTypeFullName { get; }
        public bool IsFlagsEnum { get; }
        public ulong FlagsAllBits { get; }
        public bool EnumUnderlyingSigned { get; }
        public bool IsAllowed { get; }

        public bool Equals(FilterPropertyModel other) =>
            string.Equals(AccessPath, other.AccessPath, StringComparison.Ordinal) &&
            string.Equals(LookupKey, other.LookupKey, StringComparison.Ordinal) &&
            IsAlias == other.IsAlias &&
            ValueKind == other.ValueKind &&
            IsNullableValueType == other.IsNullableValueType &&
            IsReferenceType == other.IsReferenceType &&
            string.Equals(UnderlyingTypeFullName, other.UnderlyingTypeFullName, StringComparison.Ordinal) &&
            IsFlagsEnum == other.IsFlagsEnum &&
            FlagsAllBits == other.FlagsAllBits &&
            EnumUnderlyingSigned == other.EnumUnderlyingSigned &&
            IsAllowed == other.IsAllowed;

        public override bool Equals(object? obj) => obj is FilterPropertyModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(AccessPath);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(LookupKey);
                hash = (hash * 31) + IsAlias.GetHashCode();
                hash = (hash * 31) + (int)ValueKind;
                hash = (hash * 31) + IsNullableValueType.GetHashCode();
                hash = (hash * 31) + IsReferenceType.GetHashCode();
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(UnderlyingTypeFullName);
                hash = (hash * 31) + IsFlagsEnum.GetHashCode();
                hash = (hash * 31) + FlagsAllBits.GetHashCode();
                hash = (hash * 31) + EnumUnderlyingSigned.GetHashCode();
                hash = (hash * 31) + IsAllowed.GetHashCode();
                return hash;
            }
        }
    }

    private readonly struct FilterTargetModel : IEquatable<FilterTargetModel>
    {
        public FilterTargetModel(
            string targetNamespace,
            string generatedNamespace,
            string entityShortName,
            string entityFullyQualifiedName,
            string providerClassName,
            string providerTypeParams,
            string providerTypeConstraints,
            string hintName,
            bool hasAnyFilterable,
            EquatableArray<FilterPropertyModel> properties)
        {
            TargetNamespace = targetNamespace;
            GeneratedNamespace = generatedNamespace;
            EntityShortName = entityShortName;
            EntityFullyQualifiedName = entityFullyQualifiedName;
            ProviderClassName = providerClassName;
            ProviderTypeParams = providerTypeParams;
            ProviderTypeConstraints = providerTypeConstraints;
            HintName = hintName;
            HasAnyFilterable = hasAnyFilterable;
            Properties = properties;
        }

        public string TargetNamespace { get; }
        public string GeneratedNamespace { get; }
        public string EntityShortName { get; }
        public string EntityFullyQualifiedName { get; }
        public string ProviderClassName { get; }
        public string ProviderTypeParams { get; }
        public string ProviderTypeConstraints { get; }
        public string HintName { get; }
        public bool HasAnyFilterable { get; }
        public EquatableArray<FilterPropertyModel> Properties { get; }

        public bool Equals(FilterTargetModel other) =>
            string.Equals(TargetNamespace, other.TargetNamespace, StringComparison.Ordinal) &&
            string.Equals(GeneratedNamespace, other.GeneratedNamespace, StringComparison.Ordinal) &&
            string.Equals(EntityShortName, other.EntityShortName, StringComparison.Ordinal) &&
            string.Equals(EntityFullyQualifiedName, other.EntityFullyQualifiedName, StringComparison.Ordinal) &&
            string.Equals(ProviderClassName, other.ProviderClassName, StringComparison.Ordinal) &&
            string.Equals(ProviderTypeParams, other.ProviderTypeParams, StringComparison.Ordinal) &&
            string.Equals(ProviderTypeConstraints, other.ProviderTypeConstraints, StringComparison.Ordinal) &&
            string.Equals(HintName, other.HintName, StringComparison.Ordinal) &&
            HasAnyFilterable == other.HasAnyFilterable &&
            Properties.Equals(other.Properties);

        public override bool Equals(object? obj) => obj is FilterTargetModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(TargetNamespace);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(GeneratedNamespace);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(EntityShortName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(EntityFullyQualifiedName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ProviderClassName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ProviderTypeParams);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(ProviderTypeConstraints);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(HintName);
                hash = (hash * 31) + HasAnyFilterable.GetHashCode();
                hash = (hash * 31) + Properties.GetHashCode();
                return hash;
            }
        }
    }

    /// <summary>
    /// Initializes the incremental source generator.
    /// </summary>
    /// <param name="context">The context used to register syntax providers and output source files.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (s, _) => IsCandidate(s),
                transform: static (ctx, ct) => ExtractTargetModel(ctx, ct))
            .Where(static m => m.HasValue)
            .Select(static (m, _) => m!.Value)
            .Collect()
            .Select(static (items, _) => DeduplicateAndSort(items));

        context.RegisterSourceOutput(targets, static (spc, models) =>
        {
            foreach (var model in models)
            {
                var source = GenerateFilterProviderSource(model);
                spc.AddSource(model.HintName, SourceText.From(source, Encoding.UTF8));
            }
        });
    }

    private static EquatableArray<FilterTargetModel> DeduplicateAndSort(ImmutableArray<FilterTargetModel> items)
    {
        if (items.IsDefaultOrEmpty)
            return EquatableArray<FilterTargetModel>.Empty;

        var seen = new Dictionary<string, FilterTargetModel>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!seen.ContainsKey(item.HintName))
            {
                seen.Add(item.HintName, item);
            }
        }

        var list = seen.Values.ToList();
        list.Sort(static (a, b) => string.Compare(a.HintName, b.HintName, StringComparison.Ordinal));
        return new EquatableArray<FilterTargetModel>(list.ToImmutableArray());
    }

    private static bool IsCandidate(SyntaxNode node)
    {
        if (node is not TypeDeclarationSyntax typeDecl || typeDecl.AttributeLists.Count == 0)
            return false;

        foreach (var attrList in typeDecl.AttributeLists)
        {
            foreach (var attr in attrList.Attributes)
            {
                var name = attr.Name.ToString();
                if (name is ShortAttributeName or "GenerateFilterProviderAttribute" or AttributeFullName)
                    return true;
            }
        }

        return false;
    }

    private static FilterTargetModel? ExtractTargetModel(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        var typeDecl = (TypeDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(typeDecl, cancellationToken) is not INamedTypeSymbol symbol)
            return null;

        bool hasAttribute = false;
        foreach (var attr in symbol.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() == AttributeFullName)
            {
                hasAttribute = true;
                break;
            }
        }

        if (!hasAttribute)
            return null;

        var isGlobalNs = symbol.ContainingNamespace.IsGlobalNamespace;
        var targetNs = isGlobalNs ? string.Empty : symbol.ContainingNamespace.ToDisplayString();
        var generatedNs = isGlobalNs ? "EricksonLopez.Pagination.Generated" : $"{targetNs}.Generated";

        var typeChain = GetNestedTypeChain(symbol);
        var typeParameters = CollectAllTypeParameters(typeChain);
        var baseClassName = string.Join("_", typeChain.Select(t => t.Name));
        var providerClassName = $"{baseClassName}FilterProvider";
        var typeParams = BuildTypeParametersSuffix(typeParameters);
        var typeConstraints = BuildTypeParameterConstraints(typeParameters);

        var nsHintPrefix = isGlobalNs ? string.Empty : $"{targetNs.Replace('.', '_')}_";
        var arityHintSuffix = typeParameters.Count > 0 ? $"_{typeParameters.Count}" : string.Empty;
        var hintName = $"{nsHintPrefix}{baseClassName}{arityHintSuffix}_FilterProvider.g.cs";

        var fullTypeName = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        bool rootHasAnyFilterable = TypeHasAnyFilterableProperty(symbol);

        var properties = new List<FilterPropertyModel>();
        CollectProperties(symbol, string.Empty, string.Empty, 1, rootHasAnyFilterable, properties);

        return new FilterTargetModel(
            targetNs,
            generatedNs,
            symbol.Name,
            fullTypeName,
            providerClassName,
            typeParams,
            typeConstraints,
            hintName,
            rootHasAnyFilterable,
            new EquatableArray<FilterPropertyModel>(properties.ToImmutableArray()));
    }

    private static List<INamedTypeSymbol> GetNestedTypeChain(INamedTypeSymbol symbol)
    {
        var stack = new Stack<INamedTypeSymbol>();
        var current = symbol;
        while (current is not null)
        {
            stack.Push(current);
            current = current.ContainingType;
        }
        return stack.ToList();
    }

    private static List<ITypeParameterSymbol> CollectAllTypeParameters(List<INamedTypeSymbol> typeChain)
    {
        var result = new List<ITypeParameterSymbol>();
        foreach (var type in typeChain)
        {
            foreach (var tp in type.TypeParameters)
            {
                result.Add(tp);
            }
        }
        return result;
    }

    private static string BuildTypeParametersSuffix(List<ITypeParameterSymbol> typeParameters)
    {
        if (typeParameters.Count == 0)
            return string.Empty;

        return "<" + string.Join(", ", typeParameters.Select(tp => tp.Name)) + ">";
    }

    private static string BuildTypeParameterConstraints(List<ITypeParameterSymbol> typeParameters)
    {
        if (typeParameters.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var tp in typeParameters)
        {
            var parts = new List<string>();
            if (tp.HasReferenceTypeConstraint)
                parts.Add("class");
            else if (tp.HasValueTypeConstraint && !tp.HasUnmanagedTypeConstraint)
                parts.Add("struct");
            else if (tp.HasUnmanagedTypeConstraint)
                parts.Add("unmanaged");
            else if (tp.HasNotNullConstraint)
                parts.Add("notnull");

            foreach (var constraintType in tp.ConstraintTypes)
                parts.Add(constraintType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

            if (tp.HasConstructorConstraint)
                parts.Add("new()");

            if (parts.Count > 0)
                sb.Append($" where {tp.Name} : {string.Join(", ", parts)}");
        }

        return sb.ToString();
    }

    private static IEnumerable<IPropertySymbol> GetAllPublicReadableInstanceProperties(ITypeSymbol type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var current = type;
        while (current is not null && current.SpecialType != SpecialType.System_Object)
        {
            foreach (var prop in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (prop.IsStatic ||
                    prop.DeclaredAccessibility != Accessibility.Public ||
                    prop.GetMethod is null ||
                    prop.GetMethod.DeclaredAccessibility != Accessibility.Public ||
                    prop.Parameters.Length > 0)
                {
                    continue;
                }

                if (seen.Add(prop.Name))
                    yield return prop;
            }

            current = current.BaseType;
        }
    }

    private static bool TypeHasAnyFilterableProperty(ITypeSymbol type)
    {
        foreach (var prop in GetAllPublicReadableInstanceProperties(type))
        {
            if (TryGetFilterableAttribute(prop, out _))
                return true;
        }

        return false;
    }

    private static bool TryGetFilterableAttribute(IPropertySymbol prop, out string? aliasName)
    {
        foreach (var attr in prop.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() == FilterableAttributeFullName)
            {
                aliasName = null;
                if (attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is string ctorName)
                    aliasName = ctorName;

                foreach (var named in attr.NamedArguments)
                {
                    if (named.Key == "Name" && named.Value.Value is string namedAlias)
                        aliasName = namedAlias;
                }

                return true;
            }
        }

        aliasName = null;
        return false;
    }

    private static void CollectProperties(
        ITypeSymbol currentType,
        string accessPrefix,
        string lookupPrefix,
        int depth,
        bool currentTypeHasFilterable,
        List<FilterPropertyModel> output)
    {
        foreach (var prop in GetAllPublicReadableInstanceProperties(currentType))
        {
            bool hasFilterableAttr = TryGetFilterableAttribute(prop, out var alias);
            bool isAllowed = !currentTypeHasFilterable || hasFilterableAttr;

            var accessPath = string.IsNullOrEmpty(accessPrefix) ? prop.Name : $"{accessPrefix}.{prop.Name}";
            var lookupPath = string.IsNullOrEmpty(lookupPrefix) ? prop.Name : $"{lookupPrefix}.{prop.Name}";

            var unwrapped = UnwrapNullable(prop.Type, out bool isNullableValueType);
            bool isReferenceType = !prop.Type.IsValueType;

            if (TryMapValueKind(unwrapped, out var kind, out bool isFlags, out ulong flagsAllBits, out bool enumSigned))
            {
                var underlyingFullName = unwrapped.WithNullableAnnotation(NullableAnnotation.None)
                    .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

                output.Add(new FilterPropertyModel(
                    accessPath,
                    lookupPath,
                    isAlias: false,
                    kind,
                    isNullableValueType,
                    isReferenceType,
                    underlyingFullName,
                    isFlags,
                    flagsAllBits,
                    enumSigned,
                    isAllowed));

                if (!string.IsNullOrWhiteSpace(alias))
                {
                    var aliasPath = string.IsNullOrEmpty(lookupPrefix) ? alias! : $"{lookupPrefix}.{alias}";
                    output.Add(new FilterPropertyModel(
                        accessPath,
                        aliasPath,
                        isAlias: true,
                        kind,
                        isNullableValueType,
                        isReferenceType,
                        underlyingFullName,
                        isFlags,
                        flagsAllBits,
                        enumSigned,
                        isAllowed));
                }
            }
            else if (depth < MaxPropertyDepth &&
                     unwrapped.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface &&
                     unwrapped.SpecialType == SpecialType.None &&
                     !unwrapped.ContainingNamespace.ToDisplayString().StartsWith("System", StringComparison.Ordinal))
            {
                if (!isAllowed)
                    continue;

                bool nestedHasFilterable = TypeHasAnyFilterableProperty(unwrapped);
                CollectProperties(unwrapped, accessPath, lookupPath, depth + 1, nestedHasFilterable, output);
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    var aliasPath = string.IsNullOrEmpty(lookupPrefix) ? alias! : $"{lookupPrefix}.{alias}";
                    CollectProperties(unwrapped, accessPath, aliasPath, depth + 1, nestedHasFilterable, output);
                }
            }
        }
    }

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type, out bool isNullableValueType)
    {
        if (type is INamedTypeSymbol named &&
            named.IsGenericType &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1)
        {
            isNullableValueType = true;
            return named.TypeArguments[0];
        }

        isNullableValueType = false;
        return type;
    }

    private static bool TryMapValueKind(
        ITypeSymbol type,
        out FilterValueKind kind,
        out bool isFlagsEnum,
        out ulong flagsAllBits,
        out bool enumUnderlyingSigned)
    {
        isFlagsEnum = false;
        flagsAllBits = 0;
        enumUnderlyingSigned = false;

        switch (type.SpecialType)
        {
            case SpecialType.System_String: kind = FilterValueKind.String; return true;
            case SpecialType.System_Boolean: kind = FilterValueKind.Boolean; return true;
            case SpecialType.System_Char: kind = FilterValueKind.Char; return true;
            case SpecialType.System_SByte: kind = FilterValueKind.SByte; return true;
            case SpecialType.System_Byte: kind = FilterValueKind.Byte; return true;
            case SpecialType.System_Int16: kind = FilterValueKind.Int16; return true;
            case SpecialType.System_UInt16: kind = FilterValueKind.UInt16; return true;
            case SpecialType.System_Int32: kind = FilterValueKind.Int32; return true;
            case SpecialType.System_UInt32: kind = FilterValueKind.UInt32; return true;
            case SpecialType.System_Int64: kind = FilterValueKind.Int64; return true;
            case SpecialType.System_UInt64: kind = FilterValueKind.UInt64; return true;
            case SpecialType.System_Single: kind = FilterValueKind.Single; return true;
            case SpecialType.System_Double: kind = FilterValueKind.Double; return true;
            case SpecialType.System_Decimal: kind = FilterValueKind.Decimal; return true;
            case SpecialType.System_DateTime: kind = FilterValueKind.DateTime; return true;
        }

        var fullName = type.WithNullableAnnotation(NullableAnnotation.None)
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        switch (fullName)
        {
            case "global::System.Guid": kind = FilterValueKind.Guid; return true;
            case "global::System.DateTimeOffset": kind = FilterValueKind.DateTimeOffset; return true;
            case "global::System.DateOnly": kind = FilterValueKind.DateOnly; return true;
            case "global::System.TimeOnly": kind = FilterValueKind.TimeOnly; return true;
            case "global::System.TimeSpan": kind = FilterValueKind.TimeSpan; return true;
        }

        if (type is INamedTypeSymbol named && named.TypeKind == TypeKind.Enum)
        {
            kind = FilterValueKind.Enum;
            isFlagsEnum = named.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
            var underlying = named.EnumUnderlyingType?.SpecialType ?? SpecialType.System_Int32;
            enumUnderlyingSigned = underlying is SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64;

            if (isFlagsEnum)
            {
                ulong bits = 0;
                foreach (var field in named.GetMembers().OfType<IFieldSymbol>())
                {
                    if (!field.HasConstantValue || field.ConstantValue is null)
                        continue;

                    ulong val = enumUnderlyingSigned
                        ? unchecked((ulong)Convert.ToInt64(field.ConstantValue, CultureInfo.InvariantCulture))
                        : Convert.ToUInt64(field.ConstantValue, CultureInfo.InvariantCulture);
                    bits |= val;
                }
                flagsAllBits = bits;
            }

            return true;
        }

        kind = default;
        return false;
    }

    private static string GenerateFilterProviderSource(FilterTargetModel model)
    {
        var fullTypeName = model.EntityFullyQualifiedName;
        var fullProviderName = $"{model.ProviderClassName}{model.ProviderTypeParams}";
        var escapedEntityShortName = EscapeStringLiteral(model.EntityShortName);

        var entityCref = fullTypeName.Replace("&", "&amp;").Replace("<", "{").Replace(">", "}");
        var providerCref = $"{model.ProviderClassName}{model.ProviderTypeParams}".Replace("&", "&amp;").Replace("<", "{").Replace(">", "}");

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine($"namespace {model.GeneratedNamespace}");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// Provides an AOT-safe, compile-time filter provider for <see cref=\"{entityCref}\"/>.");
        sb.AppendLine("    /// </summary>");
        if (!string.IsNullOrEmpty(model.ProviderTypeParams))
        {
            foreach (var rawTp in model.ProviderTypeParams.Trim('<', '>').Split(','))
            {
                var tpName = rawTp.Trim();
                if (!string.IsNullOrEmpty(tpName))
                {
                    var escapedTp = tpName.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
                    sb.AppendLine($"    /// <typeparam name=\"{escapedTp}\">The entity type parameter.</typeparam>");
                }
            }
        }
        sb.AppendLine($"    [global::System.CodeDom.Compiler.GeneratedCodeAttribute(\"EricksonLopez.Pagination.SourceGenerators\", \"{GeneratorVersion}\")]");
        sb.AppendLine("    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]");
        sb.AppendLine($"    public sealed class {fullProviderName} : global::EricksonLopez.Pagination.Abstractions.IFilterProvider<{fullTypeName}>{model.ProviderTypeConstraints}");
        sb.AppendLine("    {");
        sb.AppendLine("        private const int MaxComplexity = 20;");
        sb.AppendLine("        private const int MaxFilterValueLength = 1000;");
        sb.AppendLine("        private const int MaxPropertyDepth = 3;");
        sb.AppendLine();
        sb.AppendLine($"        /// <summary>Gets the shared singleton instance of <see cref=\"{providerCref}\"/>.</summary>");
        sb.AppendLine($"        public static {fullProviderName} Instance {{ get; }} = new {fullProviderName}();");
        sb.AppendLine();
        sb.AppendLine("        /// <inheritdoc/>");
        sb.AppendLine($"        public global::System.Linq.Expressions.Expression<global::System.Func<{fullTypeName}, bool>>? Build(global::EricksonLopez.Pagination.Abstractions.FilterParameters filter)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (!filter.HasValue) return null;");
        sb.AppendLine();
        sb.AppendLine($"            global::System.Linq.Expressions.Expression<global::System.Func<{fullTypeName}, bool>>? result = null;");
        sb.AppendLine("            var rawValue = filter.Value!;");
        sb.AppendLine("            var span = global::System.MemoryExtensions.AsSpan(rawValue);");
        sb.AppendLine("            int clausesCount = 0;");
        sb.AppendLine();
        sb.AppendLine("            while (!span.IsEmpty)");
        sb.AppendLine("            {");
        sb.AppendLine("                int commaIdx = global::System.MemoryExtensions.IndexOf(span, ',');");
        sb.AppendLine("                var andSegment = commaIdx >= 0 ? span.Slice(0, commaIdx) : span;");
        sb.AppendLine("                span = commaIdx >= 0 ? span.Slice(commaIdx + 1) : global::System.ReadOnlySpan<char>.Empty;");
        sb.AppendLine();
        sb.AppendLine("                if (global::System.MemoryExtensions.IsWhiteSpace(andSegment)) continue;");
        sb.AppendLine();
        sb.AppendLine($"                global::System.Linq.Expressions.Expression<global::System.Func<{fullTypeName}, bool>>? combinedOr = null;");
        sb.AppendLine();
        sb.AppendLine("                while (!andSegment.IsEmpty)");
        sb.AppendLine("                {");
        sb.AppendLine("                    int pipeIdx = global::System.MemoryExtensions.IndexOf(andSegment, '|');");
        sb.AppendLine("                    var orSegment = pipeIdx >= 0 ? andSegment.Slice(0, pipeIdx) : andSegment;");
        sb.AppendLine("                    andSegment = pipeIdx >= 0 ? andSegment.Slice(pipeIdx + 1) : global::System.ReadOnlySpan<char>.Empty;");
        sb.AppendLine();
        sb.AppendLine("                    if (global::System.MemoryExtensions.IsWhiteSpace(orSegment)) continue;");
        sb.AppendLine();
        sb.AppendLine("                    clausesCount++;");
        sb.AppendLine("                    if (clausesCount > MaxComplexity)");
        sb.AppendLine("                    {");
        sb.AppendLine("                        throw new global::System.ArgumentOutOfRangeException(");
        sb.AppendLine("                            nameof(filter),");
        sb.AppendLine("                            clausesCount,");
        sb.AppendLine("                            $\"The filter expression exceeds the maximum allowed complexity of {MaxComplexity} clauses. This limit exists to prevent Denial of Service (DoS) attacks.\");");
        sb.AppendLine("                    }");
        sb.AppendLine();
        sb.AppendLine("                    var expr = BuildClauseExpression(global::System.MemoryExtensions.Trim(orSegment));");
        sb.AppendLine("                    if (expr != null)");
        sb.AppendLine("                    {");
        sb.AppendLine("                        combinedOr = combinedOr == null ? expr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Or(combinedOr, expr);");
        sb.AppendLine("                    }");
        sb.AppendLine("                }");
        sb.AppendLine();
        sb.AppendLine("                if (combinedOr != null)");
        sb.AppendLine("                {");
        sb.AppendLine("                    result = result == null ? combinedOr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.And(result, combinedOr);");
        sb.AppendLine("                }");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            return result;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        private static global::System.Linq.Expressions.Expression<global::System.Func<{fullTypeName}, bool>>? BuildClauseExpression(global::System.ReadOnlySpan<char> segmentSpan)");
        sb.AppendLine("        {");
        sb.AppendLine("            var segment = segmentSpan.ToString();");
        sb.AppendLine("            bool negate = false;");
        sb.AppendLine("            if (segment.StartsWith('!'))");
        sb.AppendLine("            {");
        sb.AppendLine("                negate = true;");
        sb.AppendLine("                segment = segment.Substring(1).TrimStart();");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            int opIdx = 0;");
        sb.AppendLine("            while (opIdx < segment.Length && (char.IsLetterOrDigit(segment[opIdx]) || segment[opIdx] == '_' || segment[opIdx] == '.'))");
        sb.AppendLine("            {");
        sb.AppendLine("                opIdx++;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            if (opIdx == 0 || opIdx == segment.Length) return null;");
        sb.AppendLine();
        sb.AppendLine("            var fieldName = segment.Substring(0, opIdx).Trim();");
        sb.AppendLine("            if (fieldName.Length > 128)");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.ArgumentException(\"Invalid filter segment: property name exceeds maximum allowed length of 128 characters.\");");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            var remainder = segment.Substring(opIdx).TrimStart();");
        sb.AppendLine("            string? op = null;");
        sb.AppendLine("            string? valueStr = null;");
        sb.AppendLine();
        sb.AppendLine("            if (remainder.StartsWith(\"!=\", global::System.StringComparison.Ordinal)) { op = \"!=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\">=\", global::System.StringComparison.Ordinal)) { op = \">=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"<=\", global::System.StringComparison.Ordinal)) { op = \"<=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"~=\", global::System.StringComparison.Ordinal)) { op = \"~=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"^=\", global::System.StringComparison.Ordinal)) { op = \"^=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"$=\", global::System.StringComparison.Ordinal)) { op = \"$=\"; valueStr = remainder.Substring(2).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\">\", global::System.StringComparison.Ordinal)) { op = \">\"; valueStr = remainder.Substring(1).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"<\", global::System.StringComparison.Ordinal)) { op = \"<\"; valueStr = remainder.Substring(1).Trim(); }");
        sb.AppendLine("            else if (remainder.StartsWith(\"=\", global::System.StringComparison.Ordinal)) { op = \"=\"; valueStr = remainder.Substring(1).Trim(); }");
        sb.AppendLine("            else");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.ArgumentException($\"Invalid filter segment: '{segment}'. Unknown operator.\");");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            if (valueStr.Length >= 2 && valueStr[0] == '\"' && valueStr[valueStr.Length - 1] == '\"')");
        sb.AppendLine("            {");
        sb.AppendLine("                valueStr = valueStr.Substring(1, valueStr.Length - 2).Replace(\"\\\\\\\"\", \"\\\"\");");
        sb.AppendLine("            }");
        sb.AppendLine("            valueStr = valueStr.Replace(\"%7C\", \"|\", global::System.StringComparison.OrdinalIgnoreCase);");
        sb.AppendLine();
        sb.AppendLine("            if (valueStr.Length > MaxFilterValueLength)");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.ArgumentOutOfRangeException(");
        sb.AppendLine("                    nameof(segmentSpan),");
        sb.AppendLine("                    valueStr.Length,");
        sb.AppendLine("                    $\"The filter value length exceeds the maximum allowed length of {MaxFilterValueLength} characters. This limit exists to prevent Denial of Service (DoS) attacks.\");");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            var parts = fieldName.Split('.');");
        sb.AppendLine("            if (parts.Length > MaxPropertyDepth)");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.InvalidOperationException($\"Filter field '{fieldName}' exceeds the maximum allowed nesting depth of {MaxPropertyDepth}.\");");
        sb.AppendLine("            }");
        sb.AppendLine("            for (int i = 0; i < parts.Length; i++)");
        sb.AppendLine("            {");
        sb.AppendLine("                if (string.IsNullOrWhiteSpace(parts[i]))");
        sb.AppendLine("                    throw new global::System.ArgumentException(\"Filter field contains an empty segment.\");");
        sb.AppendLine("                if (parts[i].Length > 100)");
        sb.AppendLine("                    throw new global::System.InvalidOperationException($\"Filter field segment '{parts[i]}' exceeds maximum length of 100 characters.\");");
        sb.AppendLine("                for (int c = 0; c < parts[i].Length; c++)");
        sb.AppendLine("                {");
        sb.AppendLine("                    char ch = parts[i][c];");
        sb.AppendLine("                    if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_'))");
        sb.AppendLine("                        throw new global::System.ArgumentException($\"Invalid characters in filter segment: '{parts[i]}'. Only alphanumeric and underscore are allowed.\");");
        sb.AppendLine("                }");
        sb.AppendLine("            }");
        if (!model.HasAnyFilterable)
        {
            sb.AppendLine("            if (parts.Length > 1)");
            sb.AppendLine("            {");
            sb.AppendLine($"                throw new global::System.InvalidOperationException($\"Nested property filtering on '{{fieldName}}' is not permitted because type '{escapedEntityShortName}' does not define any [Filterable] properties.\");");
            sb.AppendLine("            }");
        }
        sb.AppendLine();
        sb.AppendLine("            bool isNullToken = string.Equals(valueStr, \"null\", global::System.StringComparison.OrdinalIgnoreCase);");
        sb.AppendLine($"            global::System.Linq.Expressions.Expression<global::System.Func<{fullTypeName}, bool>>? clauseExpr = null;");
        sb.AppendLine();

        // Exact-case non-alias match first, then case-insensitive non-alias, then case-insensitive alias
        var nonAliasProps = model.Properties.Where(p => !p.IsAlias).ToList();
        var aliasProps = model.Properties.Where(p => p.IsAlias).ToList();

        sb.AppendLine("            switch (fieldName)");
        sb.AppendLine("            {");
        foreach (var prop in nonAliasProps)
        {
            sb.AppendLine($"                case \"{EscapeStringLiteral(prop.LookupKey)}\":");
            sb.AppendLine("                {");
            EmitPropertyCase(sb, fullTypeName, prop);
            sb.AppendLine("                    break;");
            sb.AppendLine("                }");
        }
        sb.AppendLine("            }");
        sb.AppendLine();

        if (nonAliasProps.Count > 0 || aliasProps.Count > 0)
        {
            sb.AppendLine("            if (clauseExpr == null)");
            sb.AppendLine("            {");
            bool firstIf = true;
            foreach (var prop in nonAliasProps)
            {
                var prefix = firstIf ? "if" : "else if";
                firstIf = false;
                sb.AppendLine($"                {prefix} (string.Equals(fieldName, \"{EscapeStringLiteral(prop.LookupKey)}\", global::System.StringComparison.OrdinalIgnoreCase))");
                sb.AppendLine("                {");
                EmitPropertyCase(sb, fullTypeName, prop, indent: "                    ");
                sb.AppendLine("                }");
            }
            foreach (var prop in aliasProps)
            {
                sb.AppendLine($"                else if (string.Equals(fieldName, \"{EscapeStringLiteral(prop.LookupKey)}\", global::System.StringComparison.OrdinalIgnoreCase))");
                sb.AppendLine("                {");
                EmitPropertyCase(sb, fullTypeName, prop, indent: "                    ");
                sb.AppendLine("                }");
            }
            sb.AppendLine("                else");
            sb.AppendLine("                {");
            sb.AppendLine($"                    throw new global::System.ArgumentException($\"Property '{{fieldName}}' not found or could not be resolved from type '{escapedEntityShortName}'.\");");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine($"            throw new global::System.ArgumentException($\"Property '{{fieldName}}' not found or could not be resolved from type '{escapedEntityShortName}'.\");");
        }

        sb.AppendLine();
        sb.AppendLine("            if (clauseExpr == null) return null;");
        sb.AppendLine("            return negate ? global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Not(clauseExpr) : clauseExpr;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        return sb.ToString();
    }

    private static void EmitPropertyCase(StringBuilder sb, string fullTypeName, FilterPropertyModel prop, string indent = "                    ")
    {
        if (!prop.IsAllowed)
        {
            sb.AppendLine($"{indent}throw new global::System.ArgumentException($\"Property '{{fieldName}}' in path '{{fieldName}}' is not allowed to be filtered. It must be marked with [Filterable].\");");
            return;
        }

        var access = $"x.{prop.AccessPath}";

        if (prop.IsNullableValueType || prop.IsReferenceType)
        {
            sb.AppendLine($"{indent}if (isNullToken)");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    clauseExpr = op switch");
            sb.AppendLine($"{indent}    {{");
            sb.AppendLine($"{indent}        \"=\" => x => {access} == null,");
            sb.AppendLine($"{indent}        \"!=\" => x => {access} != null,");
            sb.AppendLine($"{indent}        _ => throw new global::System.ArgumentException($\"Cannot use operator '{{op}}' with null value on property '{{fieldName}}'.\")");
            sb.AppendLine($"{indent}    }};");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine($"{indent}else");
            sb.AppendLine($"{indent}{{");
            EmitTypedComparison(sb, fullTypeName, prop, access, indent + "    ");
            sb.AppendLine($"{indent}}}");
        }
        else
        {
            EmitTypedComparison(sb, fullTypeName, prop, access, indent);
        }
    }

    private static void EmitTypedComparison(StringBuilder sb, string fullTypeName, FilterPropertyModel prop, string access, string indent)
    {
        if (prop.ValueKind == FilterValueKind.String)
        {
            sb.AppendLine($"{indent}clauseExpr = op switch");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    \"=\" => x => {access} == valueStr,");
            sb.AppendLine($"{indent}    \"!=\" => x => {access} != valueStr,");
            sb.AppendLine($"{indent}    \"~=\" => x => {access} != null && {access}.Contains(valueStr),");
            sb.AppendLine($"{indent}    \"^=\" => x => {access} != null && {access}.StartsWith(valueStr),");
            sb.AppendLine($"{indent}    \"$=\" => x => {access} != null && {access}.EndsWith(valueStr),");
            sb.AppendLine($"{indent}    _ => throw new global::System.InvalidOperationException($\"Unsupported filter operator '{{op}}'.\")");
            sb.AppendLine($"{indent}}};");
            return;
        }

        // String-only operators (~=, ^=, $=) on non-string types return null (matches FilterPredicateBuilder)
        sb.AppendLine($"{indent}if (op is \"~=\" or \"^=\" or \"$=\")");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}    return null;");
        sb.AppendLine($"{indent}}}");

        string parseCondition = prop.ValueKind switch
        {
            FilterValueKind.Boolean => "bool.TryParse(valueStr, out var parsed)",
            FilterValueKind.SByte => "sbyte.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Byte => "byte.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Int16 => "short.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.UInt16 => "ushort.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Int32 => "int.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.UInt32 => "uint.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Int64 => "long.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.UInt64 => "ulong.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Single => "float.TryParse(valueStr, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Double => "double.TryParse(valueStr, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Decimal => "decimal.TryParse(valueStr, global::System.Globalization.NumberStyles.Number, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Guid => "global::System.Guid.TryParse(valueStr, out var parsed)",
            FilterValueKind.DateTime => "global::System.DateTime.TryParse(valueStr, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)",
            FilterValueKind.DateTimeOffset => "global::System.DateTimeOffset.TryParse(valueStr, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)",
            FilterValueKind.DateOnly => "global::System.DateOnly.TryParse(valueStr, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.None, out var parsed)",
            FilterValueKind.TimeOnly => "global::System.TimeOnly.TryParse(valueStr, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.None, out var parsed)",
            FilterValueKind.TimeSpan => "global::System.TimeSpan.TryParse(valueStr, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)",
            FilterValueKind.Enum => $"global::System.Enum.TryParse<{prop.UnderlyingTypeFullName}>(valueStr, ignoreCase: true, out var parsed)",
            _ => "false"
        };

        if (prop.ValueKind == FilterValueKind.Char)
        {
            sb.AppendLine($"{indent}if (valueStr.Length != 1) throw new global::System.ArgumentException($\"Value '{{valueStr}}' is not valid for property '{{fieldName}}'.\");");
            sb.AppendLine($"{indent}char parsed = valueStr[0];");
        }
        else if (prop.ValueKind == FilterValueKind.Enum)
        {
            sb.AppendLine($"{indent}if (!{parseCondition}) throw new global::System.ArgumentException($\"Value '{{valueStr}}' is not valid for property '{{fieldName}}'.\");");
            if (prop.IsFlagsEnum)
            {
                string bitsCast = prop.EnumUnderlyingSigned
                    ? $"unchecked((ulong)global::System.Convert.ToInt64(parsed, global::System.Globalization.CultureInfo.InvariantCulture))"
                    : $"global::System.Convert.ToUInt64(parsed, global::System.Globalization.CultureInfo.InvariantCulture)";
                sb.AppendLine($"{indent}ulong targetBits = {bitsCast};");
                sb.AppendLine($"{indent}if ((targetBits & ~{prop.FlagsAllBits}UL) != 0) throw new global::System.ArgumentException($\"Value '{{valueStr}}' is not valid for property '{{fieldName}}'.\");");
            }
            else
            {
                sb.AppendLine($"{indent}if (!global::System.Enum.IsDefined<{prop.UnderlyingTypeFullName}>(parsed)) throw new global::System.ArgumentException($\"Value '{{valueStr}}' is not valid for property '{{fieldName}}'.\");");
            }
        }
        else
        {
            sb.AppendLine($"{indent}if (!{parseCondition}) throw new global::System.ArgumentException($\"Value '{{valueStr}}' is not valid for property '{{fieldName}}'.\");");
        }

        string typedVar = prop.IsNullableValueType
            ? $"({prop.UnderlyingTypeFullName}?)parsed"
            : "parsed";

        bool supportsRelational = prop.ValueKind is not (FilterValueKind.Boolean or FilterValueKind.Guid or FilterValueKind.Enum);

        sb.AppendLine($"{indent}clauseExpr = op switch");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}    \"=\" => x => {access} == {typedVar},");
        sb.AppendLine($"{indent}    \"!=\" => x => {access} != {typedVar},");
        if (supportsRelational)
        {
            sb.AppendLine($"{indent}    \">\" => x => {access} > {typedVar},");
            sb.AppendLine($"{indent}    \">=\" => x => {access} >= {typedVar},");
            sb.AppendLine($"{indent}    \"<\" => x => {access} < {typedVar},");
            sb.AppendLine($"{indent}    \"<=\" => x => {access} <= {typedVar},");
        }
        sb.AppendLine($"{indent}    _ => throw new global::System.InvalidOperationException($\"Unsupported filter operator '{{op}}'.\")");
        sb.AppendLine($"{indent}}};");
    }

    private static string EscapeStringLiteral(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
