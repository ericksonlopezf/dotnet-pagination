// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Immutable;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.SourceGenerators;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace EricksonLopez.Pagination.SourceGenerators.Tests;

public class CursorDecoderGeneratorTests
{
    // ExpectedEmptyRegistry moved to GeneratorTestSnippets.cs

    private static CSharpCompilation CreateCompilation(string source, string assemblyName = "TestCompilation")
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location) &&
                        !(a.GetName().Name?.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal) ?? false))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .Concat(new[]
            {
                // We need basic types like string, int, etc.
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                // We need to simulate our EricksonLopez.Pagination types if possible, or just define them in source
            });

        return CSharpCompilation.Create(assemblyName,
            new[] { syntaxTree },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string GeneratedSource) RunGenerator(string source, string assemblyName = "TestCompilation")
    {
        var compilation = CreateCompilation(source + GeneratorTestSnippets.DummySource, assemblyName);
        var generator = new CursorDecoderGenerator();
        var driver = CSharpGeneratorDriver.Create(generator);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        var generatedSyntaxTree = outputCompilation.SyntaxTrees
            .FirstOrDefault(t => t.FilePath.EndsWith("CursorDecoderInitializer.g.cs", StringComparison.Ordinal));

        var compilationErrors = outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (compilationErrors.Count > 0)
        {
            throw new InvalidOperationException("Compilation errors: " + string.Join(", ", compilationErrors.Select(e => e.ToString())));
        }

        return (diagnostics, generatedSyntaxTree?.ToString() ?? string.Empty);
    }

    [Fact]
    public void Generator_WithoutPaginationInvocations_DoesNotGenerateSource()
    {
        var source = GeneratorTestSnippets.Generator_WithoutPaginationInvocations_DoesNotGenerateSource_Source;

        var (diagnostics, generatedSource) = RunGenerator(source);

        diagnostics.Should().BeEmpty();
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithPrimitiveTypeInvocation_DoesNotGenerateRegistration()
    {
        var source = GeneratorTestSnippets.Generator_WithPrimitiveTypeInvocation_DoesNotGenerateRegistration_Source;

        var (diagnostics, generatedSource) = RunGenerator(source);
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithCustomType_GeneratesRegistrationAndTryParse()
    {
        var source = GeneratorTestSnippets.Generator_WithCustomType_GeneratesRegistrationAndTryParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("registry.Register<global::Test.MyCustomType>");
        generatedSource.Should().Contain("global::Test.MyCustomType.TryParse(s, global::System.Globalization.CultureInfo.InvariantCulture, out global::Test.MyCustomType result)");
    }

    [Fact]
    public void Generator_WithCustomTypeWithoutTryParse_GeneratesRegistrationWithConvert()
    {
        var source = GeneratorTestSnippets.Generator_WithCustomTypeWithoutTryParse_GeneratesRegistrationWithConvert_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
        diagnostics.Should().ContainSingle();
        diagnostics[0].Id.Should().Be("PAG001");
        diagnostics[0].Severity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_TargetMethodNamesAndAssembliesAreMatched()
    {
        var source = GeneratorTestSnippets.Generator_TargetMethodNamesAndAssembliesAreMatched_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.Dapper");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.DapperType>");
    }

    [Fact]
    public void Generator_DecodeAfterAndBefore_AreMatched()
    {
        var source = GeneratorTestSnippets.Generator_DecodeAfterAndBefore_AreMatched_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.AfterType>");
        generatedSource.Should().Contain("Register<global::Test.BeforeType>");
    }

    [Fact]
    public void Generator_WithParseMethod_GeneratesRegistrationWithParse()
    {
        var source = GeneratorTestSnippets.Generator_WithParseMethod_GeneratesRegistrationWithParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.TypeWithParse.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture)");
    }

    [Fact]
    public void Generator_WithIParsable_GeneratesRegistrationWithParse()
    {
        var source = GeneratorTestSnippets.Generator_WithIParsable_GeneratesRegistrationWithParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.ParsableType.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture)");
    }

    [Fact]
    public void Generator_TargetAssembliesAreMatched_MongoDB()
    {
        var source = GeneratorTestSnippets.Generator_TargetAssembliesAreMatched_MongoDB_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.MongoDB");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.MongoType>");
    }

    [Fact]
    public void Generator_WithPrimitiveTypeInvocations_DoesNotGenerateRegistration()
    {
        var source = GeneratorTestSnippets.Generator_WithPrimitiveTypeInvocations_DoesNotGenerateRegistration_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }
    [Fact]
    public void Generator_WithEnumType_GeneratesRegistrationWithEnumParse()
    {
        var source = GeneratorTestSnippets.Generator_WithEnumType_GeneratesRegistrationWithEnumParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::System.Enum.Parse<global::Test.MyEnum>(s, ignoreCase: true)");
    }

    [Fact]
    public void Generator_WithParseStringOnly_GeneratesRegistrationWithParseString()
    {
        var source = GeneratorTestSnippets.Generator_WithParseStringOnly_GeneratesRegistrationWithParseString_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.MyParseType.Parse(s)");
    }

    [Fact]
    public void Generator_WithKeysetBuilderAscending_GeneratesRegistration()
    {
        var source = GeneratorTestSnippets.Generator_WithKeysetBuilderAscending_GeneratesRegistration_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.AscType>");
    }

    [Fact]
    public void Generator_WithKeysetBuilderDescending_GeneratesRegistration()
    {
        var source = GeneratorTestSnippets.Generator_WithKeysetBuilderDescending_GeneratesRegistration_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.DescType>");
    }

    [Fact]
    public void Generator_ToCursorPagedList_IsMatched()
    {
        var source = GeneratorTestSnippets.Generator_ToCursorPagedList_IsMatched_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.SyncType>");
    }

    [Fact]
    public void Generator_TargetAssembliesAreMatched_MongoCursor()
    {
        var source = GeneratorTestSnippets.Generator_TargetAssembliesAreMatched_MongoCursor_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.MongoDB");
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("Register<global::Test.MongoCursorType>");
    }

    [Fact]
    public void Generator_WithFourTypeArguments_DoesNotThrow()
    {
        var source = GeneratorTestSnippets.Generator_WithFourTypeArguments_DoesNotThrow_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.MongoDB");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithFakePaginationMethod_DoesNotGenerate()
    {
        var source = GeneratorTestSnippets.Generator_WithFakePaginationMethod_DoesNotGenerate_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.Fake");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithTryParseInvalidSignature_DoesNotGenerateTryParse()
    {
        var source = GeneratorTestSnippets.Generator_WithTryParseInvalidSignature_DoesNotGenerateTryParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithParseInvalidSignature_DoesNotGenerateParse()
    {
        var source = GeneratorTestSnippets.Generator_WithParseInvalidSignature_DoesNotGenerateParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        generatedSource.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generator_WithISpanParsable_GeneratesParse()
    {
        var source = GeneratorTestSnippets.Generator_WithISpanParsable_GeneratesParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        diagnostics.Should().BeEmpty();
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.SpanParsableType.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture)");
    }

    [Fact]
    public void Generator_WithIParsable_GeneratesParse()
    {
        var source = GeneratorTestSnippets.Generator_WithIParsable_GeneratesParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        diagnostics.Should().BeEmpty();
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.ParsableType.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture)");
    }

    [Fact]
    public void Generator_WithFormatProviderParseOnly_GeneratesParse()
    {
        var source = GeneratorTestSnippets.Generator_WithFormatProviderParseOnly_GeneratesParse_Source;

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        diagnostics.Should().BeEmpty();
        generatedSource.Should().NotBeEmpty();
        generatedSource.Should().Contain("global::Test.FormatProviderParseType.Parse(s, global::System.Globalization.CultureInfo.InvariantCulture)");
    }

    [Fact]
    public void Generator_CoversAllSemanticFilterAndTypeArgumentBranches()
    {
        // 1. Unresolved symbol (symbol == null)
        var unresolvedComp = CreateCompilation("public class Broken { void M() { UnknownReceiver.ToCursorPagedListAsync(); } }");
        GeneratorDriver unresolvedDriver = CSharpGeneratorDriver.Create(new CursorDecoderGenerator());
        unresolvedDriver = unresolvedDriver.RunGenerators(unresolvedComp);
        unresolvedDriver.GetRunResult().GeneratedTrees.Should().HaveCount(1);

        // 2. DecodeAfter in wrong class within EricksonLopez.Pagination + non-extension ToCursorPagedListAsync + 2 and 3 type args
        var coreSource = @"
namespace EricksonLopez.Pagination
{
    public static class WrongDecoderClass
    {
        public static T DecodeAfter<T>(this object p) => default!;
    }
    public class InstanceCursorClass
    {
        public void ToCursorPagedListAsync<T>() { }
    }
    public static class WrongCoreCursorExt
    {
        public static void ToCursorPagedListAsync<T>(this int src) { }
    }
    public static class CursorPagedListExtensions
    {
        public static void ToCursorPagedListAsync<TEntity, TKey>(this object src) { }
        public static void ToCursorPagedList<TDoc, TProj, TKey>(this object src) { }
        public static void ToCursorPagedList(this object src) { }
    }
}
namespace Test
{
    using EricksonLopez.Pagination;
    public enum TwoArgKey { A }
    public enum ThreeArgKey { B }
    public enum IgnoredWrongClassKey { C }
    public class Runner
    {
        public void Execute(object o)
        {
            o.DecodeAfter<TwoArgKey>();
            new InstanceCursorClass().ToCursorPagedListAsync<TwoArgKey>();
            42.ToCursorPagedListAsync<IgnoredWrongClassKey>();
            o.ToCursorPagedListAsync<string, TwoArgKey>();
            o.ToCursorPagedList<string, int, ThreeArgKey>();
            o.ToCursorPagedList();
        }
    }
}";
        var (coreDiag, coreGen) = RunGenerator(coreSource, "EricksonLopez.Pagination");
        coreDiag.Should().BeEmpty();
        coreGen.Should().Contain("Register<global::Test.TwoArgKey>");
        coreGen.Should().Contain("Register<global::Test.ThreeArgKey>");

        // 3. Keyset.Ascending in wrong class/assembly + non-generic KeysetBuilder.Ascending + DecodeAfter in wrong assembly
        var nonMatchSource = @"
namespace Custom
{
    public class KeysetHelper
    {
        public KeysetHelper Ascending<T>() => this;
        public KeysetHelper Descending<T>() => this;
    }
    public static class OtherExt
    {
        public static T DecodeBefore<T>(this object o) => default!;
    }
    public class Runner
    {
        public void Execute(KeysetHelper Keyset, object o)
        {
            Keyset.Ascending<int>();
            Keyset.Descending<int>();
            o.DecodeBefore<int>();
        }
    }
}";
        var (nonMatchDiag, nonMatchGen) = RunGenerator(nonMatchSource, "OtherAssembly");
        nonMatchDiag.Should().BeEmpty();
        nonMatchGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));

        // 4. Non-generic KeysetBuilder.Ascending(string) in EricksonLopez.Pagination.EntityFrameworkCore (typeArgs.Length == 0) + wrong class in EF Core
        var efNonGenericSource = @"
namespace EricksonLopez.Pagination.EntityFrameworkCore
{
    public class KeysetBuilder
    {
        public KeysetBuilder Ascending(string prop) => this;
    }
    public class OtherKeysetClass
    {
        public OtherKeysetClass Ascending<T>() => this;
    }
    public static class WrongEfExt
    {
        public static void ToCursorPagedListAsync<T>(this object o) { }
    }
}
namespace Test
{
    using EricksonLopez.Pagination.EntityFrameworkCore;
    public class Runner
    {
        public void Execute(KeysetBuilder Keyset, OtherKeysetClass keysetOther, object o)
        {
            Keyset.Ascending(""Id"");
            keysetOther.Ascending<int>();
            o.ToCursorPagedListAsync<int>();
        }
    }
}";
        var (_, efGen) = RunGenerator(efNonGenericSource, "EricksonLopez.Pagination.EntityFrameworkCore");
        efGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));

        // 5. Wrong class in Dapper and MongoDB assemblies
        var dapperWrongSource = @"
namespace EricksonLopez.Pagination.Dapper
{
    public static class WrongDapperExt { public static void ToCursorPagedListAsync<T>(this object o) { } }
}
namespace Test { using EricksonLopez.Pagination.Dapper; public class R { void M(object o) { o.ToCursorPagedListAsync<int>(); } } }";
        var (_, dapperGen) = RunGenerator(dapperWrongSource, "EricksonLopez.Pagination.Dapper");
        dapperGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));

        var mongoWrongSource = @"
namespace EricksonLopez.Pagination.MongoDB
{
    public static class WrongMongoExt { public static void ToCursorPagedListAsync<T>(this object o) { } }
}
namespace Test { using EricksonLopez.Pagination.MongoDB; public class R { void M(object o) { o.ToCursorPagedListAsync<int>(); } } }";
        var (_, mongoGen) = RunGenerator(mongoWrongSource, "EricksonLopez.Pagination.MongoDB");
        mongoGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Property(MaxTest = 20)]
    public bool Generator_IsDeterministic_ForAnyValidTypeName(NonNull<string> typeNameInput)
    {
        var raw = typeNameInput.Get;
        var sanitized = new string(raw.Where(char.IsLetter).ToArray());
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized.Length > 15)
        {
            sanitized = "GeneratedEntity";
        }
        var validTypeName = "Type" + sanitized;

        var source = $@"
        namespace EricksonLopez.Pagination.EntityFrameworkCore {{
            public static class QueryableExtensions {{
                public static void ToCursorPagedListAsync<T>(this object o) {{}}
            }}
        }}
        namespace TestNamespace
        {{
            using EricksonLopez.Pagination.EntityFrameworkCore;
            public class {validTypeName}
            {{
                public static bool TryParse(string s, System.IFormatProvider? p, out {validTypeName} r)
                {{
                    r = new {validTypeName}();
                    return true;
                }}
            }}
            public class Program
            {{
                public static void Main()
                {{
                    new object().ToCursorPagedListAsync<{validTypeName}>();
                }}
            }}
        }}";

        var (diag1, src1) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        var (diag2, src2) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");

        return diag1.Length == diag2.Length && src1 == src2 && src1.Contains(validTypeName);
    }

    [Property(MaxTest = 20)]
    public bool Generator_EmitsValidDecoders_ForCustomTypesWithTryParse(PositiveInt propertySeed)
    {
        var suffix = propertySeed.Get % 1000;
        var source = $@"
        namespace EricksonLopez.Pagination.EntityFrameworkCore {{
            public static class QueryableExtensions {{
                public static void ToCursorPagedListAsync<T>(this object o) {{}}
            }}
        }}
        namespace TestModel
        {{
            using EricksonLopez.Pagination.EntityFrameworkCore;
            public class CustomId{suffix}
            {{
                public static bool TryParse(string s, System.IFormatProvider? p, out CustomId{suffix} r)
                {{
                    r = new CustomId{suffix}();
                    return true;
                }}
            }}
            public class Program
            {{
                public static void Main()
                {{
                    new object().ToCursorPagedListAsync<CustomId{suffix}>();
                }}
            }}
        }}";

        var (diagnostics, generatedSource) = RunGenerator(source, "EricksonLopez.Pagination.EntityFrameworkCore");
        return diagnostics.IsEmpty &&
               generatedSource.Contains($"registry.Register<global::TestModel.CustomId{suffix}>") &&
               generatedSource.Contains($"global::TestModel.CustomId{suffix}.TryParse(s, global::System.Globalization.CultureInfo.InvariantCulture, out global::TestModel.CustomId{suffix} result)");
    }

    [Fact]
    public void Generator_IncrementalCaching_ProducesCachedOutputOnUnrelatedEdit()
    {
        var baseSource = GeneratorTestSnippets.Generator_WithCustomType_GeneratesRegistrationAndTryParse_Source + GeneratorTestSnippets.DummySource;
        var tree1 = CSharpSyntaxTree.ParseText(baseSource);
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location) &&
                        !(a.GetName().Name?.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal) ?? false))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>();

        var comp1 = CSharpCompilation.Create("EricksonLopez.Pagination.EntityFrameworkCore", new[] { tree1 }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var generator = new CursorDecoderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(comp1);
        var run1 = driver.GetRunResult().Results[0];
        run1.TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs)
            .Should().Contain(o => o.Reason == IncrementalStepRunReason.New);

        // Unrelated edit (add comment & unrelated helper class)
        var tree2 = CSharpSyntaxTree.ParseText(baseSource + "\n// Unrelated comment\npublic class UnrelatedEdit { public int X { get; set; } }");
        var comp2 = comp1.ReplaceSyntaxTree(tree1, tree2);

        driver = driver.RunGenerators(comp2);
        var run2 = driver.GetRunResult().Results[0];
        var reasons = run2.TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        reasons.Should().NotBeEmpty();
        reasons.Should().OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void Generator_SupportsLocalKeysetBuilder_DecodeAfterAsync_LinqToDB_Nullable_And_LangVersion10()
    {
        var source = @"
        namespace EricksonLopez.Pagination.Abstractions {
            public interface ICursorEncoder {}
            public interface ICursorDecoderRegistry {}
        }
        namespace EricksonLopez.Pagination {
            public class CursorPaginationParameters { public string? After; public string? Before; }
            public class InMemoryCursorDecoderRegistry : EricksonLopez.Pagination.Abstractions.ICursorDecoderRegistry {
                public void Register<T>(System.Func<string, T> d) {}
            }
            public static class CursorPaginationParametersExtensions {
                public static System.Threading.Tasks.ValueTask<TCursor?> DecodeAfterAsync<TCursor>(this CursorPaginationParameters parameters, EricksonLopez.Pagination.Abstractions.ICursorEncoder? cursorEncoder = null) where TCursor : struct => default;
            }
        }
        namespace EricksonLopez.Pagination.LinqToDB {
            public class KeysetBuilder<T> {
                public KeysetBuilder<T> Ascending<TProp>(System.Linq.Expressions.Expression<System.Func<T, TProp>> selector) => this;
            }
            public static class CursorPaginationLinqToDBExtensions {
                public static void ToCursorPagedListAsync<T, TKey>(this object o) {}
            }
        }
        namespace Microsoft.Extensions.DependencyInjection {
            public interface IServiceCollection {}
            public static class ServiceCollectionServiceExtensions {
                public static IServiceCollection AddSingleton<TService>(this IServiceCollection services, TService impl) where TService : class => services;
            }
        }
        namespace Test {
            using EricksonLopez.Pagination;
            using EricksonLopez.Pagination.LinqToDB;
            public enum LocalKeyKind { One, Two }
            public class CustomKey { public static CustomKey Parse(string s, System.IFormatProvider? p) => new(); }
            public class AsyncKey { public static AsyncKey Parse(string s, System.IFormatProvider? p) => new(); }
            public class LinqKey { public static LinqKey Parse(string s, System.IFormatProvider? p) => new(); }
            public struct StructAsyncKey { public static StructAsyncKey Parse(string s, System.IFormatProvider? p) => new(); }
            public class Entity { public LocalKeyKind? Kind { get; set; } }
            public class Host {
                public void Run<TGeneric>(CursorPaginationParameters p, object o, KeysetBuilder<Entity> builder) {
                    builder.Ascending(e => e.Kind);
                    p.DecodeAfterAsync<StructAsyncKey>();
                    o.ToCursorPagedListAsync<Entity, LinqKey>();
                    o.ToCursorPagedListAsync<Entity, TGeneric>();
                }
            }
        }";

        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp10));
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location) &&
                        !(a.GetName().Name?.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal) ?? false))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>();
        var comp = CSharpCompilation.Create("EricksonLopez.Pagination.LinqToDB", new[] { tree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var driver = CSharpGeneratorDriver.Create(new[] { new CursorDecoderGenerator().AsSourceGenerator() }, parseOptions: new CSharpParseOptions(LanguageVersion.CSharp10));
        driver.RunGeneratorsAndUpdateCompilation(comp, out var outputComp, out var diagnostics);

        diagnostics.Should().BeEmpty();
        outputComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var generated = outputComp.SyntaxTrees.First(t => t.FilePath.EndsWith("CursorDecoderInitializer.g.cs", StringComparison.Ordinal)).ToString();
        generated.Should().Contain("Register<global::Test.LocalKeyKind>");
        generated.Should().Contain("Register<global::Test.LinqKey>");
        generated.Should().NotContain("TGeneric");
        generated.Should().Contain("[global::System.Runtime.CompilerServices.ModuleInitializerAttribute]");
        generated.Should().Contain("[global::System.CodeDom.Compiler.GeneratedCodeAttribute");
        generated.Should().Contain("[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]");

        var coreComp = CSharpCompilation.Create("EricksonLopez.Pagination", new[] { tree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var coreDriver = CSharpGeneratorDriver.Create(new[] { new CursorDecoderGenerator().AsSourceGenerator() }, parseOptions: new CSharpParseOptions(LanguageVersion.CSharp10));
        coreDriver.RunGeneratorsAndUpdateCompilation(coreComp, out var coreOutput, out var coreDiag);
        coreDiag.Should().BeEmpty();
        coreOutput.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var coreGenerated = coreOutput.SyntaxTrees.First(t => t.FilePath.EndsWith("CursorDecoderInitializer.g.cs", StringComparison.Ordinal)).ToString();
        coreGenerated.Should().Contain("Register<global::Test.StructAsyncKey>");
    }
}
