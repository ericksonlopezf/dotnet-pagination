// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace EricksonLopez.Pagination.SourceGenerators.Tests;

public class MutantKillerTests
{
    private static readonly MetadataReference[] BaseReferences = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic &&
                    !string.IsNullOrWhiteSpace(a.Location) &&
                    !(a.GetName().Name?.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal) ?? false))
        .Select(a => (MetadataReference)MetadataReference.CreateFromFile(a.Location))
        .ToArray();

    private static readonly MetadataReference[] FilterReferences = BaseReferences
        .Concat(new MetadataReference[]
        {
            MetadataReference.CreateFromFile(typeof(IFilterProvider<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(GenerateFilterProviderAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FilterExpressionExtensions).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location)
        })
        .ToArray();

    private static CSharpCompilation CreateFilterCompilation(string source, string assemblyName = "FilterMutantAsm")
    {
        var fullSource = "using System;\nusing EricksonLopez.Pagination.Abstractions;\n" + source;
        return CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(fullSource) },
            FilterReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static CSharpCompilation CreateDecoderCompilation(string source, string assemblyName)
    {
        return CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source) },
            BaseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Fact]
    public void CursorDecoder_CoversAllAdaptersMethodsSortedOrderIncrementalAndDiagnosticMetadata()
    {
        const string sharedHeader = @"
namespace System {
    public interface IParsable<TSelf> where TSelf : IParsable<TSelf> {}
    public interface ISpanParsable<TSelf> : IParsable<TSelf> where TSelf : ISpanParsable<TSelf> {}
}
namespace CustomNs {
    public interface IParsable<T> {}
    public interface ISpanParsable<T> {}
}
namespace Microsoft.Extensions.DependencyInjection {
    public interface IServiceCollection {}
    public static class ServiceCollectionServiceExtensions {
        public static IServiceCollection AddSingleton<TService>(this IServiceCollection services, TService impl) where TService : class => services;
    }
}
namespace EricksonLopez.Pagination.Abstractions {
    public interface ICursorEncoder {}
    public interface ICursorDecoderRegistry {}
}
namespace EricksonLopez.Pagination {
    public class CursorPaginationParameters {}
    public class InMemoryCursorDecoderRegistry : EricksonLopez.Pagination.Abstractions.ICursorDecoderRegistry {
        public void Register<T>(System.Func<string, T> d) {}
    }
}";

        // 1. Core methods + distinct key types + sorted order + negative checks + non-static/private Parse + Derived IParsable/ISpanParsable + Nullable<Enum> + 1-arg Box<Enum>
        var coreSrc = sharedHeader + @"
namespace EricksonLopez.Pagination {
    public static class CursorPaginationParametersExtensions {
        public static T DecodeAfter<T>(this CursorPaginationParameters p) => default!;
        public static System.Threading.Tasks.ValueTask<T?> DecodeAfterAsync<T>(this CursorPaginationParameters p) => default;
        public static T? DecodeAfterReference<T>(this CursorPaginationParameters p) where T : class => default;
        public static T? DecodeBeforeReference<T>(this CursorPaginationParameters p) where T : class => default;
        public static System.Threading.Tasks.ValueTask<T?> DecodeAfterReferenceAsync<T>(this CursorPaginationParameters p) where T : class => default;
        public static System.Threading.Tasks.ValueTask<T?> DecodeBeforeReferenceAsync<T>(this CursorPaginationParameters p) where T : class => default;
    }
    public static class WrongParamExt {
        public static T DecodeAfter<T>(this int p) => default!;
    }
    public static class CursorPagedListExtensions {
        public static void ToCursorPagedListAsync<T, TKey>(this object q) {}
        public static void ToCursorPagedList<T, TKey>(this object q) {}
    }
    public static class WrongCoreExt {
        public static void ToCursorPagedListAsync<T, TKey>(this int q) {}
    }
    public class InstanceCursorHost {
        public void ToCursorPagedListAsync<TKey>() {}
        public void AsKeysetStreamAsync<TKey>() {}
    }
}
namespace TestKeys {
    using EricksonLopez.Pagination;
    public enum NullableEnumKey { One, Two }
    public struct Box<T> {}
    public class ZebraKey { public static ZebraKey Parse(string s) => new(); }
    public class AlphaKey { public static AlphaKey Parse(string s) => new(); }
    public class KeyAfterRef { public static KeyAfterRef Parse(string s) => new(); }
    public class KeyBeforeRef { public static KeyBeforeRef Parse(string s) => new(); }
    public class KeyAfterRefAsync { public static KeyAfterRefAsync Parse(string s) => new(); }
    public class KeyBeforeRefAsync { public static KeyBeforeRefAsync Parse(string s) => new(); }
    public class KeyCoreAsync { public static KeyCoreAsync Parse(string s) => new(); }
    public class KeyCoreSync { public static KeyCoreSync Parse(string s) => new(); }

    public class BaseParsable : System.IParsable<BaseParsable> {
        public static BaseParsable Parse(string s, System.IFormatProvider? p) => new();
    }
    public class DerivedParsable : BaseParsable {}

    public class BaseSpanParsable : System.ISpanParsable<BaseSpanParsable> {
        public static BaseSpanParsable Parse(string s, System.IFormatProvider? p) => new();
    }
    public class DerivedSpanParsable : BaseSpanParsable {}

    public class FakeCustomParsable : CustomNs.IParsable<FakeCustomParsable>, CustomNs.ISpanParsable<FakeCustomParsable> {}
    public class InstanceFmtParse { public InstanceFmtParse Parse(string s, System.IFormatProvider? p) => this; }
    public class PrivateFmtParse { private static PrivateFmtParse Parse(string s, System.IFormatProvider? p) => new(); }
    public class BadKey {}
    public class IgnoredInstanceKey { public static IgnoredInstanceKey Parse(string s) => new(); }
    public class IgnoredWrongParamClassKey { public static IgnoredWrongParamClassKey Parse(string s) => new(); }
    public class IgnoredWrongCoreClassKey { public static IgnoredWrongCoreClassKey Parse(string s) => new(); }

    public class Runner {
        public void Run(CursorPaginationParameters p, object q) {
            p.DecodeAfter<ZebraKey>();
            p.DecodeAfter<AlphaKey>();
            p.DecodeAfterAsync<NullableEnumKey?>();
            p.DecodeAfterReference<KeyAfterRef>();
            p.DecodeBeforeReference<KeyBeforeRef>();
            p.DecodeAfterReferenceAsync<KeyAfterRefAsync>();
            p.DecodeBeforeReferenceAsync<KeyBeforeRefAsync>();
            q.ToCursorPagedListAsync<Runner, KeyCoreAsync>();
            q.ToCursorPagedList<Runner, KeyCoreSync>();
            p.DecodeAfter<DerivedParsable>();
            p.DecodeAfter<DerivedSpanParsable>();
            p.DecodeAfter<FakeCustomParsable>();
            p.DecodeAfter<InstanceFmtParse>();
            p.DecodeAfter<PrivateFmtParse>();
            p.DecodeAfter<BadKey>();
            p.DecodeAfter<Box<NullableEnumKey>>();
            new InstanceCursorHost().ToCursorPagedListAsync<IgnoredInstanceKey>();
            new InstanceCursorHost().AsKeysetStreamAsync<IgnoredInstanceKey>();
            WrongParamExt.DecodeAfter<IgnoredWrongParamClassKey>(42);
            WrongCoreExt.ToCursorPagedListAsync<Runner, IgnoredWrongCoreClassKey>(42);
        }
    }
}";
        var coreComp = CreateDecoderCompilation(coreSrc, "EricksonLopez.Pagination");
        var coreDriver = CSharpGeneratorDriver.Create(new CursorDecoderGenerator()).RunGenerators(coreComp);
        var coreResult = coreDriver.GetRunResult();
        var coreGen = coreResult.GeneratedTrees.Single().ToString();

        coreGen.Should().Contain("Register<global::TestKeys.AlphaKey>");
        coreGen.Should().Contain("Register<global::TestKeys.ZebraKey>");
        coreGen.IndexOf("AlphaKey", StringComparison.Ordinal).Should().BeLessThan(coreGen.IndexOf("ZebraKey", StringComparison.Ordinal));
        coreGen.Should().Contain("Register<global::TestKeys.NullableEnumKey>");
        coreGen.Should().NotContain("System.Nullable<");
        coreGen.Should().Contain("Register<global::TestKeys.KeyAfterRef>");
        coreGen.Should().Contain("Register<global::TestKeys.KeyBeforeRef>");
        coreGen.Should().Contain("Register<global::TestKeys.KeyAfterRefAsync>");
        coreGen.Should().Contain("Register<global::TestKeys.KeyBeforeRefAsync>");
        coreGen.Should().Contain("Register<global::TestKeys.KeyCoreAsync>");
        coreGen.Should().Contain("Register<global::TestKeys.KeyCoreSync>");
        coreGen.Should().Contain("Register<global::TestKeys.DerivedParsable>");
        coreGen.Should().Contain("Register<global::TestKeys.DerivedSpanParsable>");
        coreGen.Should().NotContain("IgnoredInstanceKey");
        coreGen.Should().NotContain("IgnoredWrongParamClassKey");
        coreGen.Should().NotContain("IgnoredWrongCoreClassKey");

        coreResult.Diagnostics.Should().HaveCount(5);
        var badKeyDiag = coreResult.Diagnostics.Single(d => d.GetMessage().Contains("BadKey", StringComparison.Ordinal));
        badKeyDiag.Id.Should().Be("PAG001");
        badKeyDiag.Severity.Should().Be(DiagnosticSeverity.Error);
        badKeyDiag.Descriptor.Title.ToString().Should().Be("Unsupported Cursor Key Type");
        badKeyDiag.GetMessage().Should().Be("The type 'BadKey' cannot be automatically decoded by the source generator. It must implement IParsable or have a valid Parse/TryParse method.");
        badKeyDiag.Descriptor.Category.Should().Be("Pagination");
        badKeyDiag.Descriptor.HelpLinkUri.Should().Be("https://github.com/ericksonlopezf/dotnet-pagination/blob/main/src/EricksonLopez.Pagination.SourceGenerators/README.md#pag001");

        // 2. Incremental caching when adding HandledPrimitive (DeduplicateAndSort continues past HandledPrimitive)
        var t1 = CSharpSyntaxTree.ParseText(sharedHeader + @"
namespace EricksonLopez.Pagination {
    public static class CursorPaginationParametersExtensions {
        public static T DecodeAfter<T>(this CursorPaginationParameters p) => default!;
    }
}
namespace IncTest {
    using EricksonLopez.Pagination;
    public class IncKey { public static IncKey Parse(string s) => new(); }
    public class C { void M(CursorPaginationParameters p) { p.DecodeAfter<IncKey>(); } }
}");
        var t2 = CSharpSyntaxTree.ParseText(sharedHeader + @"
namespace EricksonLopez.Pagination {
    public static class CursorPaginationParametersExtensions {
        public static T DecodeAfter<T>(this CursorPaginationParameters p) => default!;
    }
}
namespace IncTest {
    using EricksonLopez.Pagination;
    public class IncKey { public static IncKey Parse(string s) => new(); }
    public class C { void M(CursorPaginationParameters p) { p.DecodeAfter<IncKey>(); p.DecodeAfter<int>(); } }
}");
        var incComp1 = CSharpCompilation.Create("EricksonLopez.Pagination", new[] { t1 }, BaseReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver incDriver = CSharpGeneratorDriver.Create(
            new[] { new CursorDecoderGenerator().AsSourceGenerator() },
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
        incDriver = incDriver.RunGenerators(incComp1);
        incDriver = incDriver.RunGenerators(incComp1.ReplaceSyntaxTree(t1, t2));
        var incReasons = incDriver.GetRunResult().Results[0].TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        incReasons.Should().NotBeEmpty();
        incReasons.Should().OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);

        // 3. Per-assembly adapters + negative wrong-class / wrong-assembly checks using custom parsable keys
        var adaptersSrc = sharedHeader + @"
namespace EricksonLopez.Pagination.Dapper {
    public static class DbConnectionCursorExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class WrongDapperExt { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
}
namespace EricksonLopez.Pagination.EntityFrameworkCore {
    public class KeysetBuilder<T> {
        public KeysetBuilder<T> Ascending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
        public KeysetBuilder<T> Descending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public class WrongEfBuilder<T> {
        public WrongEfBuilder<T> Ascending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public static class QueryableExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class KeysetStreamingExtensions { public static void AsKeysetStreamAsync<T, TKey>(this object o) {} }
    public static class KeysetPartitioningExtensions { public static void PartitionByKeysetAsync<T, TKey>(this object o) {} }
    public static class WrongEfExt { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
}
namespace EricksonLopez.Pagination.LinqToDB {
    public class KeysetBuilder<T> {
        public KeysetBuilder<T> Ascending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
        public KeysetBuilder<T> Descending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public class WrongL2dbBuilder<T> {
        public WrongL2dbBuilder<T> Ascending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public static class CursorPaginationLinqToDBExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class QueryableCursorProjectionExtensions { public static void ToCursorPagedListAsync<T, TProj, TKey>(this object o) {} }
    public static class WrongL2dbExt { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
}
namespace EricksonLopez.Pagination.MongoDB {
    public static class MongoCursorPaginationExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class FindFluentPaginationExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class MongoObjectIdPaginationExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
    public static class WrongMongoExt { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
}
namespace EricksonLopez.Pagination {
    public static class CursorPaginationParametersExtensions { public static T DecodeAfter<T>(this CursorPaginationParameters p) => default!; }
    public static class CursorPagedListExtensions { public static void ToCursorPagedListAsync<T, TKey>(this object o) {} }
}
namespace AdapterKeys {
    public class KeyDapper { public static KeyDapper Parse(string s) => new(); }
    public class KeyWrongDapper { public static KeyWrongDapper Parse(string s) => new(); }
    public class KeyEfQ { public static KeyEfQ Parse(string s) => new(); }
    public class KeyEfStream { public static KeyEfStream Parse(string s) => new(); }
    public class KeyEfPart { public static KeyEfPart Parse(string s) => new(); }
    public class KeyEfAsc { public static KeyEfAsc Parse(string s) => new(); }
    public class KeyEfDesc { public static KeyEfDesc Parse(string s) => new(); }
    public class KeyWrongEf { public static KeyWrongEf Parse(string s) => new(); }
    public class KeyL2dbCursor { public static KeyL2dbCursor Parse(string s) => new(); }
    public class KeyL2dbProj { public static KeyL2dbProj Parse(string s) => new(); }
    public class KeyL2dbAsc { public static KeyL2dbAsc Parse(string s) => new(); }
    public class KeyL2dbDesc { public static KeyL2dbDesc Parse(string s) => new(); }
    public class KeyWrongL2db { public static KeyWrongL2db Parse(string s) => new(); }
    public class KeyMongoCursor { public static KeyMongoCursor Parse(string s) => new(); }
    public class KeyMongoFind { public static KeyMongoFind Parse(string s) => new(); }
    public class KeyMongoObjId { public static KeyMongoObjId Parse(string s) => new(); }
    public class KeyWrongMongo { public static KeyWrongMongo Parse(string s) => new(); }
    public class KeyWrongAsmCore { public static KeyWrongAsmCore Parse(string s) => new(); }
    public class KeyWrongAsmParam { public static KeyWrongAsmParam Parse(string s) => new(); }

    public class Ent {
        public KeyEfAsc EfA { get; set; } = new();
        public KeyEfDesc EfD { get; set; } = new();
        public KeyL2dbAsc L2A { get; set; } = new();
        public KeyL2dbDesc L2D { get; set; } = new();
        public KeyWrongEf Wef { get; set; } = new();
        public KeyWrongL2db Wl2 { get; set; } = new();
    }
    public class Run {
        public void Go(
            object o,
            EricksonLopez.Pagination.CursorPaginationParameters cp,
            EricksonLopez.Pagination.EntityFrameworkCore.KeysetBuilder<Ent> efB,
            EricksonLopez.Pagination.EntityFrameworkCore.WrongEfBuilder<Ent> wEfB,
            EricksonLopez.Pagination.LinqToDB.KeysetBuilder<Ent> l2B,
            EricksonLopez.Pagination.LinqToDB.WrongL2dbBuilder<Ent> wL2B) {
            EricksonLopez.Pagination.Dapper.DbConnectionCursorExtensions.ToCursorPagedListAsync<Ent, KeyDapper>(o);
            EricksonLopez.Pagination.Dapper.WrongDapperExt.ToCursorPagedListAsync<Ent, KeyWrongDapper>(o);

            EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions.ToCursorPagedListAsync<Ent, KeyEfQ>(o);
            EricksonLopez.Pagination.EntityFrameworkCore.KeysetStreamingExtensions.AsKeysetStreamAsync<Ent, KeyEfStream>(o);
            EricksonLopez.Pagination.EntityFrameworkCore.KeysetPartitioningExtensions.PartitionByKeysetAsync<Ent, KeyEfPart>(o);
            efB.Ascending(x => x.EfA);
            efB.Descending(x => x.EfD);
            EricksonLopez.Pagination.EntityFrameworkCore.WrongEfExt.ToCursorPagedListAsync<Ent, KeyWrongEf>(o);
            wEfB.Ascending(x => x.Wef);

            EricksonLopez.Pagination.LinqToDB.CursorPaginationLinqToDBExtensions.ToCursorPagedListAsync<Ent, KeyL2dbCursor>(o);
            EricksonLopez.Pagination.LinqToDB.QueryableCursorProjectionExtensions.ToCursorPagedListAsync<Ent, Ent, KeyL2dbProj>(o);
            l2B.Ascending(x => x.L2A);
            l2B.Descending(x => x.L2D);
            EricksonLopez.Pagination.LinqToDB.WrongL2dbExt.ToCursorPagedListAsync<Ent, KeyWrongL2db>(o);
            wL2B.Ascending(x => x.Wl2);

            EricksonLopez.Pagination.MongoDB.MongoCursorPaginationExtensions.ToCursorPagedListAsync<Ent, KeyMongoCursor>(o);
            EricksonLopez.Pagination.MongoDB.FindFluentPaginationExtensions.ToCursorPagedListAsync<Ent, KeyMongoFind>(o);
            EricksonLopez.Pagination.MongoDB.MongoObjectIdPaginationExtensions.ToCursorPagedListAsync<Ent, KeyMongoObjId>(o);
            EricksonLopez.Pagination.MongoDB.WrongMongoExt.ToCursorPagedListAsync<Ent, KeyWrongMongo>(o);

            EricksonLopez.Pagination.CursorPaginationParametersExtensions.DecodeAfter<KeyWrongAsmParam>(cp);
            EricksonLopez.Pagination.CursorPagedListExtensions.ToCursorPagedListAsync<Ent, KeyWrongAsmCore>(o);
        }
    }
}";

        string GenFor(string asm)
        {
            var c = CreateDecoderCompilation(adaptersSrc, asm);
            var d = CSharpGeneratorDriver.Create(new CursorDecoderGenerator()).RunGenerators(c);
            d.GetRunResult().Diagnostics.Should().BeEmpty();
            return d.GetRunResult().GeneratedTrees.Single().ToString();
        }

        var dapperGen = GenFor("EricksonLopez.Pagination.Dapper");
        dapperGen.Should().Contain("Register<global::AdapterKeys.KeyDapper>");
        dapperGen.Should().NotContain("KeyWrongDapper");
        dapperGen.Should().NotContain("KeyEfQ");
        dapperGen.Should().NotContain("KeyL2dbCursor");
        dapperGen.Should().NotContain("KeyMongoCursor");
        dapperGen.Should().NotContain("KeyWrongAsmParam");
        dapperGen.Should().NotContain("KeyWrongAsmCore");

        var efGen = GenFor("EricksonLopez.Pagination.EntityFrameworkCore");
        efGen.Should().Contain("Register<global::AdapterKeys.KeyEfQ>");
        efGen.Should().Contain("Register<global::AdapterKeys.KeyEfStream>");
        efGen.Should().Contain("Register<global::AdapterKeys.KeyEfPart>");
        efGen.Should().Contain("Register<global::AdapterKeys.KeyEfAsc>");
        efGen.Should().Contain("Register<global::AdapterKeys.KeyEfDesc>");
        efGen.Should().NotContain("KeyWrongEf");
        efGen.Should().NotContain("KeyL2dbCursor");
        efGen.Should().NotContain("KeyDapper");

        var l2Gen = GenFor("EricksonLopez.Pagination.LinqToDB");
        l2Gen.Should().Contain("Register<global::AdapterKeys.KeyL2dbCursor>");
        l2Gen.Should().Contain("Register<global::AdapterKeys.KeyL2dbProj>");
        l2Gen.Should().Contain("Register<global::AdapterKeys.KeyL2dbAsc>");
        l2Gen.Should().Contain("Register<global::AdapterKeys.KeyL2dbDesc>");
        l2Gen.Should().NotContain("KeyWrongL2db");
        l2Gen.Should().NotContain("KeyEfQ");

        var mongoGen = GenFor("EricksonLopez.Pagination.MongoDB");
        mongoGen.Should().Contain("Register<global::AdapterKeys.KeyMongoCursor>");
        mongoGen.Should().Contain("Register<global::AdapterKeys.KeyMongoFind>");
        mongoGen.Should().Contain("Register<global::AdapterKeys.KeyMongoObjId>");
        mongoGen.Should().NotContain("KeyWrongMongo");
        mongoGen.Should().NotContain("KeyDapper");

        var otherGen = GenFor("CompletelyUnrelatedAssembly");
        otherGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FilterProvider_ExactGeneratedSourceSnapshot_CoversAllFormattingNullChecksAndEmptyEntity()
    {
        var source = @"
namespace SnapNs;

[GenerateFilterProvider]
public class SnapBox<T> where T : class, new()
{
    public string? Name { get; set; }
    public int? NullableCount { get; set; }
    [Filterable(""alias_code"")]
    public int Code { get; set; }
}

[GenerateFilterProvider]
public class EmptySnap
{
}
";
        var comp = CreateFilterCompilation(source);
        var driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator()).RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var diags);
        diags.Should().BeEmpty();
        outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var trees = driver.GetRunResult().GeneratedTrees;
        trees.Should().HaveCount(2);

        // Alphabetical HintName ordering: EmptySnap comes before SnapBox_1
        Path.GetFileName(trees[0].FilePath).Should().Be("SnapNs_EmptySnap_FilterProvider.g.cs");
        Path.GetFileName(trees[1].FilePath).Should().Be("SnapNs_SnapBox_1_FilterProvider.g.cs");

        const string expectedEmpty = @"// <auto-generated/>
#nullable enable

namespace SnapNs.Generated
{
    /// <summary>
    /// Provides an AOT-safe, compile-time filter provider for <see cref=""global::SnapNs.EmptySnap""/>.
    /// </summary>
    [global::System.CodeDom.Compiler.GeneratedCodeAttribute(""EricksonLopez.Pagination.SourceGenerators"", ""3.0.0"")]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]
    public sealed class EmptySnapFilterProvider : global::EricksonLopez.Pagination.Abstractions.IFilterProvider<global::SnapNs.EmptySnap>
    {
        private const int MaxComplexity = 20;
        private const int MaxFilterValueLength = 1000;
        private const int MaxPropertyDepth = 3;

        /// <summary>Gets the shared singleton instance of <see cref=""EmptySnapFilterProvider""/>.</summary>
        public static EmptySnapFilterProvider Instance { get; } = new EmptySnapFilterProvider();

        /// <inheritdoc/>
        public global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.EmptySnap, bool>>? Build(global::EricksonLopez.Pagination.Abstractions.FilterParameters filter)
        {
            if (!filter.HasValue) return null;

            global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.EmptySnap, bool>>? result = null;
            var rawValue = filter.Value!;
            var span = global::System.MemoryExtensions.AsSpan(rawValue);
            int clausesCount = 0;

            while (!span.IsEmpty)
            {
                int commaIdx = global::System.MemoryExtensions.IndexOf(span, ',');
                var andSegment = commaIdx >= 0 ? span.Slice(0, commaIdx) : span;
                span = commaIdx >= 0 ? span.Slice(commaIdx + 1) : global::System.ReadOnlySpan<char>.Empty;

                if (global::System.MemoryExtensions.IsWhiteSpace(andSegment)) continue;

                global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.EmptySnap, bool>>? combinedOr = null;

                while (!andSegment.IsEmpty)
                {
                    int pipeIdx = global::System.MemoryExtensions.IndexOf(andSegment, '|');
                    var orSegment = pipeIdx >= 0 ? andSegment.Slice(0, pipeIdx) : andSegment;
                    andSegment = pipeIdx >= 0 ? andSegment.Slice(pipeIdx + 1) : global::System.ReadOnlySpan<char>.Empty;

                    if (global::System.MemoryExtensions.IsWhiteSpace(orSegment)) continue;

                    clausesCount++;
                    if (clausesCount > MaxComplexity)
                    {
                        throw new global::System.ArgumentOutOfRangeException(
                            nameof(filter),
                            clausesCount,
                            $""The filter expression exceeds the maximum allowed complexity of {MaxComplexity} clauses. This limit exists to prevent Denial of Service (DoS) attacks."");
                    }

                    var expr = BuildClauseExpression(global::System.MemoryExtensions.Trim(orSegment));
                    if (expr != null)
                    {
                        combinedOr = combinedOr == null ? expr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Or(combinedOr, expr);
                    }
                }

                if (combinedOr != null)
                {
                    result = result == null ? combinedOr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.And(result, combinedOr);
                }
            }

            return result;
        }

        private static global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.EmptySnap, bool>>? BuildClauseExpression(global::System.ReadOnlySpan<char> segmentSpan)
        {
            var segment = segmentSpan.ToString();
            bool negate = false;
            if (segment.StartsWith('!'))
            {
                negate = true;
                segment = segment.Substring(1).TrimStart();
            }

            int opIdx = 0;
            while (opIdx < segment.Length && (char.IsLetterOrDigit(segment[opIdx]) || segment[opIdx] == '_' || segment[opIdx] == '.'))
            {
                opIdx++;
            }

            if (opIdx == 0 || opIdx == segment.Length) return null;

            var fieldName = segment.Substring(0, opIdx).Trim();
            if (fieldName.Length > 128)
            {
                throw new global::System.ArgumentException(""Invalid filter segment: property name exceeds maximum allowed length of 128 characters."");
            }

            var remainder = segment.Substring(opIdx).TrimStart();
            string? op = null;
            string? valueStr = null;

            if (remainder.StartsWith(""!="", global::System.StringComparison.Ordinal)) { op = ""!=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith("">="", global::System.StringComparison.Ordinal)) { op = "">=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""<="", global::System.StringComparison.Ordinal)) { op = ""<=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""~="", global::System.StringComparison.Ordinal)) { op = ""~=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""^="", global::System.StringComparison.Ordinal)) { op = ""^=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""$="", global::System.StringComparison.Ordinal)) { op = ""$=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith("">"", global::System.StringComparison.Ordinal)) { op = "">""; valueStr = remainder.Substring(1).Trim(); }
            else if (remainder.StartsWith(""<"", global::System.StringComparison.Ordinal)) { op = ""<""; valueStr = remainder.Substring(1).Trim(); }
            else if (remainder.StartsWith(""="", global::System.StringComparison.Ordinal)) { op = ""=""; valueStr = remainder.Substring(1).Trim(); }
            else
            {
                throw new global::System.ArgumentException($""Invalid filter segment: '{segment}'. Unknown operator."");
            }

            if (valueStr.Length >= 2 && valueStr[0] == '""' && valueStr[valueStr.Length - 1] == '""')
            {
                valueStr = valueStr.Substring(1, valueStr.Length - 2).Replace(""\\\"""", ""\"""");
            }
            valueStr = valueStr.Replace(""%7C"", ""|"", global::System.StringComparison.OrdinalIgnoreCase);

            if (valueStr.Length > MaxFilterValueLength)
            {
                throw new global::System.ArgumentOutOfRangeException(
                    nameof(segmentSpan),
                    valueStr.Length,
                    $""The filter value length exceeds the maximum allowed length of {MaxFilterValueLength} characters. This limit exists to prevent Denial of Service (DoS) attacks."");
            }

            var parts = fieldName.Split('.');
            if (parts.Length > MaxPropertyDepth)
            {
                throw new global::System.InvalidOperationException($""Filter field '{fieldName}' exceeds the maximum allowed nesting depth of {MaxPropertyDepth}."");
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(parts[i]))
                    throw new global::System.ArgumentException(""Filter field contains an empty segment."");
                if (parts[i].Length > 100)
                    throw new global::System.InvalidOperationException($""Filter field segment '{parts[i]}' exceeds maximum length of 100 characters."");
                for (int c = 0; c < parts[i].Length; c++)
                {
                    char ch = parts[i][c];
                    if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_'))
                        throw new global::System.ArgumentException($""Invalid characters in filter segment: '{parts[i]}'. Only alphanumeric and underscore are allowed."");
                }
            }
            if (parts.Length > 1)
            {
                throw new global::System.InvalidOperationException($""Nested property filtering on '{fieldName}' is not permitted because type 'EmptySnap' does not define any [Filterable] properties."");
            }

            bool isNullToken = string.Equals(valueStr, ""null"", global::System.StringComparison.OrdinalIgnoreCase);
            global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.EmptySnap, bool>>? clauseExpr = null;

            switch (fieldName)
            {
            }

            throw new global::System.ArgumentException($""Property '{fieldName}' not found or could not be resolved from type 'EmptySnap'."");

            if (clauseExpr == null) return null;
            return negate ? global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Not(clauseExpr) : clauseExpr;
        }
    }
}
";
        trees[0].ToString().ReplaceLineEndings("\n").Should().Be(expectedEmpty.ReplaceLineEndings("\n"));

        const string expectedSnapBox = @"// <auto-generated/>
#nullable enable

namespace SnapNs.Generated
{
    /// <summary>
    /// Provides an AOT-safe, compile-time filter provider for <see cref=""global::SnapNs.SnapBox{T}""/>.
    /// </summary>
    /// <typeparam name=""T"">The entity type parameter.</typeparam>
    [global::System.CodeDom.Compiler.GeneratedCodeAttribute(""EricksonLopez.Pagination.SourceGenerators"", ""3.0.0"")]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]
    public sealed class SnapBoxFilterProvider<T> : global::EricksonLopez.Pagination.Abstractions.IFilterProvider<global::SnapNs.SnapBox<T>> where T : class, new()
    {
        private const int MaxComplexity = 20;
        private const int MaxFilterValueLength = 1000;
        private const int MaxPropertyDepth = 3;

        /// <summary>Gets the shared singleton instance of <see cref=""SnapBoxFilterProvider{T}""/>.</summary>
        public static SnapBoxFilterProvider<T> Instance { get; } = new SnapBoxFilterProvider<T>();

        /// <inheritdoc/>
        public global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.SnapBox<T>, bool>>? Build(global::EricksonLopez.Pagination.Abstractions.FilterParameters filter)
        {
            if (!filter.HasValue) return null;

            global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.SnapBox<T>, bool>>? result = null;
            var rawValue = filter.Value!;
            var span = global::System.MemoryExtensions.AsSpan(rawValue);
            int clausesCount = 0;

            while (!span.IsEmpty)
            {
                int commaIdx = global::System.MemoryExtensions.IndexOf(span, ',');
                var andSegment = commaIdx >= 0 ? span.Slice(0, commaIdx) : span;
                span = commaIdx >= 0 ? span.Slice(commaIdx + 1) : global::System.ReadOnlySpan<char>.Empty;

                if (global::System.MemoryExtensions.IsWhiteSpace(andSegment)) continue;

                global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.SnapBox<T>, bool>>? combinedOr = null;

                while (!andSegment.IsEmpty)
                {
                    int pipeIdx = global::System.MemoryExtensions.IndexOf(andSegment, '|');
                    var orSegment = pipeIdx >= 0 ? andSegment.Slice(0, pipeIdx) : andSegment;
                    andSegment = pipeIdx >= 0 ? andSegment.Slice(pipeIdx + 1) : global::System.ReadOnlySpan<char>.Empty;

                    if (global::System.MemoryExtensions.IsWhiteSpace(orSegment)) continue;

                    clausesCount++;
                    if (clausesCount > MaxComplexity)
                    {
                        throw new global::System.ArgumentOutOfRangeException(
                            nameof(filter),
                            clausesCount,
                            $""The filter expression exceeds the maximum allowed complexity of {MaxComplexity} clauses. This limit exists to prevent Denial of Service (DoS) attacks."");
                    }

                    var expr = BuildClauseExpression(global::System.MemoryExtensions.Trim(orSegment));
                    if (expr != null)
                    {
                        combinedOr = combinedOr == null ? expr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Or(combinedOr, expr);
                    }
                }

                if (combinedOr != null)
                {
                    result = result == null ? combinedOr : global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.And(result, combinedOr);
                }
            }

            return result;
        }

        private static global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.SnapBox<T>, bool>>? BuildClauseExpression(global::System.ReadOnlySpan<char> segmentSpan)
        {
            var segment = segmentSpan.ToString();
            bool negate = false;
            if (segment.StartsWith('!'))
            {
                negate = true;
                segment = segment.Substring(1).TrimStart();
            }

            int opIdx = 0;
            while (opIdx < segment.Length && (char.IsLetterOrDigit(segment[opIdx]) || segment[opIdx] == '_' || segment[opIdx] == '.'))
            {
                opIdx++;
            }

            if (opIdx == 0 || opIdx == segment.Length) return null;

            var fieldName = segment.Substring(0, opIdx).Trim();
            if (fieldName.Length > 128)
            {
                throw new global::System.ArgumentException(""Invalid filter segment: property name exceeds maximum allowed length of 128 characters."");
            }

            var remainder = segment.Substring(opIdx).TrimStart();
            string? op = null;
            string? valueStr = null;

            if (remainder.StartsWith(""!="", global::System.StringComparison.Ordinal)) { op = ""!=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith("">="", global::System.StringComparison.Ordinal)) { op = "">=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""<="", global::System.StringComparison.Ordinal)) { op = ""<=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""~="", global::System.StringComparison.Ordinal)) { op = ""~=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""^="", global::System.StringComparison.Ordinal)) { op = ""^=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith(""$="", global::System.StringComparison.Ordinal)) { op = ""$=""; valueStr = remainder.Substring(2).Trim(); }
            else if (remainder.StartsWith("">"", global::System.StringComparison.Ordinal)) { op = "">""; valueStr = remainder.Substring(1).Trim(); }
            else if (remainder.StartsWith(""<"", global::System.StringComparison.Ordinal)) { op = ""<""; valueStr = remainder.Substring(1).Trim(); }
            else if (remainder.StartsWith(""="", global::System.StringComparison.Ordinal)) { op = ""=""; valueStr = remainder.Substring(1).Trim(); }
            else
            {
                throw new global::System.ArgumentException($""Invalid filter segment: '{segment}'. Unknown operator."");
            }

            if (valueStr.Length >= 2 && valueStr[0] == '""' && valueStr[valueStr.Length - 1] == '""')
            {
                valueStr = valueStr.Substring(1, valueStr.Length - 2).Replace(""\\\"""", ""\"""");
            }
            valueStr = valueStr.Replace(""%7C"", ""|"", global::System.StringComparison.OrdinalIgnoreCase);

            if (valueStr.Length > MaxFilterValueLength)
            {
                throw new global::System.ArgumentOutOfRangeException(
                    nameof(segmentSpan),
                    valueStr.Length,
                    $""The filter value length exceeds the maximum allowed length of {MaxFilterValueLength} characters. This limit exists to prevent Denial of Service (DoS) attacks."");
            }

            var parts = fieldName.Split('.');
            if (parts.Length > MaxPropertyDepth)
            {
                throw new global::System.InvalidOperationException($""Filter field '{fieldName}' exceeds the maximum allowed nesting depth of {MaxPropertyDepth}."");
            }
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(parts[i]))
                    throw new global::System.ArgumentException(""Filter field contains an empty segment."");
                if (parts[i].Length > 100)
                    throw new global::System.InvalidOperationException($""Filter field segment '{parts[i]}' exceeds maximum length of 100 characters."");
                for (int c = 0; c < parts[i].Length; c++)
                {
                    char ch = parts[i][c];
                    if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_'))
                        throw new global::System.ArgumentException($""Invalid characters in filter segment: '{parts[i]}'. Only alphanumeric and underscore are allowed."");
                }
            }

            bool isNullToken = string.Equals(valueStr, ""null"", global::System.StringComparison.OrdinalIgnoreCase);
            global::System.Linq.Expressions.Expression<global::System.Func<global::SnapNs.SnapBox<T>, bool>>? clauseExpr = null;

            switch (fieldName)
            {
                case ""Name"":
                {
                    throw new global::System.ArgumentException($""Property '{fieldName}' in path '{fieldName}' is not allowed to be filtered. It must be marked with [Filterable]."");
                    break;
                }
                case ""NullableCount"":
                {
                    throw new global::System.ArgumentException($""Property '{fieldName}' in path '{fieldName}' is not allowed to be filtered. It must be marked with [Filterable]."");
                    break;
                }
                case ""Code"":
                {
                    if (op is ""~="" or ""^="" or ""$="")
                    {
                        return null;
                    }
                    if (!int.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)) throw new global::System.ArgumentException($""Value '{valueStr}' is not valid for property '{fieldName}'."");
                    clauseExpr = op switch
                    {
                        ""="" => x => x.Code == parsed,
                        ""!="" => x => x.Code != parsed,
                        "">"" => x => x.Code > parsed,
                        "">="" => x => x.Code >= parsed,
                        ""<"" => x => x.Code < parsed,
                        ""<="" => x => x.Code <= parsed,
                        _ => throw new global::System.InvalidOperationException($""Unsupported filter operator '{op}'."")
                    };
                    break;
                }
            }

            if (clauseExpr == null)
            {
                if (string.Equals(fieldName, ""Name"", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    throw new global::System.ArgumentException($""Property '{fieldName}' in path '{fieldName}' is not allowed to be filtered. It must be marked with [Filterable]."");
                }
                else if (string.Equals(fieldName, ""NullableCount"", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    throw new global::System.ArgumentException($""Property '{fieldName}' in path '{fieldName}' is not allowed to be filtered. It must be marked with [Filterable]."");
                }
                else if (string.Equals(fieldName, ""Code"", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    if (op is ""~="" or ""^="" or ""$="")
                    {
                        return null;
                    }
                    if (!int.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)) throw new global::System.ArgumentException($""Value '{valueStr}' is not valid for property '{fieldName}'."");
                    clauseExpr = op switch
                    {
                        ""="" => x => x.Code == parsed,
                        ""!="" => x => x.Code != parsed,
                        "">"" => x => x.Code > parsed,
                        "">="" => x => x.Code >= parsed,
                        ""<"" => x => x.Code < parsed,
                        ""<="" => x => x.Code <= parsed,
                        _ => throw new global::System.InvalidOperationException($""Unsupported filter operator '{op}'."")
                    };
                }
                else if (string.Equals(fieldName, ""alias_code"", global::System.StringComparison.OrdinalIgnoreCase))
                {
                    if (op is ""~="" or ""^="" or ""$="")
                    {
                        return null;
                    }
                    if (!int.TryParse(valueStr, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var parsed)) throw new global::System.ArgumentException($""Value '{valueStr}' is not valid for property '{fieldName}'."");
                    clauseExpr = op switch
                    {
                        ""="" => x => x.Code == parsed,
                        ""!="" => x => x.Code != parsed,
                        "">"" => x => x.Code > parsed,
                        "">="" => x => x.Code >= parsed,
                        ""<"" => x => x.Code < parsed,
                        ""<="" => x => x.Code <= parsed,
                        _ => throw new global::System.InvalidOperationException($""Unsupported filter operator '{op}'."")
                    };
                }
                else
                {
                    throw new global::System.ArgumentException($""Property '{fieldName}' not found or could not be resolved from type 'SnapBox'."");
                }
            }

            if (clauseExpr == null) return null;
            return negate ? global::EricksonLopez.Pagination.Abstractions.FilterExpressionExtensions.Not(clauseExpr) : clauseExpr;
        }
    }
}
";
        trees[1].ToString().ReplaceLineEndings("\n").Should().Be(expectedSnapBox.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FilterProvider_CoversAllRemainingSemanticRuntimeAndBoundaryCases()
    {
        // 1. IsCandidate incremental step check on unrelated attribute
        var unrelatedComp = CreateFilterCompilation("[System.Serializable] public class PlainSerial { public int Id { get; set; } }");
        GeneratorDriver incDriver = CSharpGeneratorDriver.Create(
            new[] { new FilterProviderGenerator().AsSourceGenerator() },
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
        incDriver = incDriver.RunGenerators(unrelatedComp);
        var runRes = incDriver.GetRunResult();
        runRes.GeneratedTrees.Should().BeEmpty();
        runRes.Results[0].TrackedSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs).Should().HaveCount(1);

        // 2. Comprehensive semantic cases
        // Global namespace HintName check (no leading underscore)
        var globalComp = CreateFilterCompilation("[GenerateFilterProvider] public class GlobalOnlySnap { public int Id { get; set; } }");
        var globalDriver = CSharpGeneratorDriver.Create(new FilterProviderGenerator()).RunGenerators(globalComp);
        Path.GetFileName(globalDriver.GetRunResult().GeneratedTrees.Single().FilePath).Should().Be("GlobalOnlySnap_FilterProvider.g.cs");

        var source = @"
namespace DeepMutant;

[Flags, Obsolete]
public enum MultiAttrSignedSByteFlags : sbyte
{
    None = 0,
    Read = 1,
    Write = 2,
    ReadWrite = Read | Write,
    HighBit = -128
}

[Flags]
public enum HighULongFlags : ulong
{
    None = 0,
    Low = 1,
    Top = 1UL << 63
}

[Flags]
public enum ShortSignedFlags : short
{
    None = 0,
    Min = short.MinValue
}

[Flags]
public enum LongSignedFlags : long
{
    None = 0,
    Min = long.MinValue
}

public class Level4Class { public int TooDeepLeaf { get; set; } }
public class Level3Leaf {
    [Filterable(""leaf_alias"")]
    public int Val { get; set; }
    public Level4Class Level4 { get; set; } = new();
}
public class Level2Wrap {
    [Filterable(""sub_alias"")]
    public Level3Leaf Sub { get; set; } = new();
}

[GenerateFilterProvider]
public class DeepRoot
{
    [Filterable(""n_alias"")]
    public Level2Wrap Mid { get; set; } = new();

    [Filterable]
    public Uri? SysUri { get; set; }

    [Filterable]
    public int[]? IntArr { get; set; }

    [Filterable]
    public object? ObjProp { get; set; }

    [Filterable(""a\""b\\c"")]
    public int EscProp { get; set; }

    [Filterable]
    public string? Text { get; set; }

    [Filterable]
    public int? NullNum { get; set; }

    [Filterable]
    public int NonNullNum { get; set; }

    [Filterable]
    public bool Flag { get; set; }

    [Filterable]
    public MultiAttrSignedSByteFlags SFlags { get; set; }

    [Filterable]
    public HighULongFlags UFlags { get; set; }

    [Filterable]
    public ShortSignedFlags ShortFlags { get; set; }

    [Filterable]
    public LongSignedFlags LongFlags { get; set; }

    [Filterable]
    public System.AttributeTargets MetadataFlags { get; set; }
}

[GenerateFilterProvider]
public class CaseAndCollision
{
    public int name { get; set; }
    public int Name { get; set; }
}

[GenerateFilterProvider]
public class AliasPriority
{
    [Filterable(""Id"")]
    public int Other { get; set; }
    [Filterable]
    public int Id { get; set; }
}

[GenerateFilterProvider]
public class UnconstrainedGeneric<T>
{
    public int Id { get; set; }
    public string this[int i] => string.Empty;
}

[GenerateFilterProvider]
public class AllConstraints<TClass, TNotNull>
    where TClass : class
    where TNotNull : notnull
{
    public int Id { get; set; }
}
";
        var comp = CreateFilterCompilation(source);
        var driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator())
            .RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var diags);
        diags.Should().BeEmpty();
        outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var trees = driver.GetRunResult().GeneratedTrees;
        var deepTree = trees.Single(t => Path.GetFileName(t.FilePath) == "DeepMutant_DeepRoot_FilterProvider.g.cs").ToString();
        deepTree.Should().NotContain("Mid.Sub.Level4.TooDeepLeaf");
        deepTree.Should().NotContain("n_alias.Sub.Level4.TooDeepLeaf");
        deepTree.Should().NotContain("n_alias.sub_alias.Level4.TooDeepLeaf");
        deepTree.Should().NotContain("SysUri.");
        deepTree.Should().NotContain("IntArr.");
        deepTree.Should().NotContain("ObjProp.");
        deepTree.Should().Contain("a\\\"b\\\\c");
        deepTree.Should().Contain("(int?)parsed");

        var unconstrainedTree = trees.Single(t => Path.GetFileName(t.FilePath) == "DeepMutant_UnconstrainedGeneric_1_FilterProvider.g.cs").ToString();
        unconstrainedTree.Should().NotContain("where T");
        unconstrainedTree.Should().NotContain("this[]");

        var allConstraintsTree = trees.Single(t => Path.GetFileName(t.FilePath) == "DeepMutant_AllConstraints_2_FilterProvider.g.cs").ToString();
        allConstraintsTree.Should().Contain("where TClass : class where TNotNull : notnull");

        using var ms = new MemoryStream();
        var emit = outComp.Emit(ms);
        emit.Success.Should().BeTrue(string.Join("; ", emit.Diagnostics));
        var asm = Assembly.Load(ms.ToArray());

        // DeepRoot runtime tests
        var rootType = asm.GetType("DeepMutant.DeepRoot")!;
        var rootProvType = asm.GetType("DeepMutant.Generated.DeepRootFilterProvider")!;
        var rootProv = rootProvType.GetProperty("Instance")!.GetValue(null)!;
        var build = rootProvType.GetMethod("Build")!;

        dynamic entity = Activator.CreateInstance(rootType)!;
        entity.Mid.Sub.Val = 42;
        entity.EscProp = 9;
        entity.Text = "Alpha";
        entity.NullNum = 5;
        entity.NonNullNum = 10;
        entity.Flag = true;
        rootType.GetProperty("SFlags")!.SetValue((object)entity, Enum.ToObject(asm.GetType("DeepMutant.MultiAttrSignedSByteFlags")!, (sbyte)-128));
        rootType.GetProperty("UFlags")!.SetValue((object)entity, Enum.ToObject(asm.GetType("DeepMutant.HighULongFlags")!, 1UL << 63));
        rootType.GetProperty("ShortFlags")!.SetValue((object)entity, Enum.ToObject(asm.GetType("DeepMutant.ShortSignedFlags")!, short.MinValue));
        rootType.GetProperty("LongFlags")!.SetValue((object)entity, Enum.ToObject(asm.GetType("DeepMutant.LongSignedFlags")!, long.MinValue));
        entity.MetadataFlags = AttributeTargets.Class | AttributeTargets.Method;

        bool Eval(string expr)
        {
            var lambda = (System.Linq.Expressions.LambdaExpression?)build.Invoke(rootProv, new object[] { FilterParameters.From(expr) });
            lambda.Should().NotBeNull();
            return (bool)lambda!.Compile().DynamicInvoke((object)entity)!;
        }

        // Nested alias paths (depth 2 and depth 3) + standalone alias
        Eval("Mid.sub_alias.leaf_alias=42").Should().BeTrue();
        Eval("n_alias.sub_alias.Val=42").Should().BeTrue();
        Eval("n_alias.sub_alias.leaf_alias=42").Should().BeTrue();
        Eval("n_alias.sub_alias.leaf_alias=99").Should().BeFalse();

        // Quote/backslash escaped alias compiles cleanly; runtime field validation rejects non-alphanumeric chars
        Action escAct = () => build.Invoke(rootProv, new object[] { FilterParameters.From("a\"b\\c=9") });
        escAct.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // != null and != valueStr on string & Nullable<int>
        Eval("Text!=null").Should().BeTrue();
        Eval("NullNum!=null").Should().BeTrue();
        Eval("Text!=Beta").Should().BeTrue();
        Eval("Text!=Alpha").Should().BeFalse();

        entity.Text = null;
        entity.NullNum = null;
        Eval("Text!=null").Should().BeFalse();
        Eval("NullNum!=null").Should().BeFalse();

        // Signed/unsigned/composite/metadata [Flags] enums
        Eval("SFlags=-128").Should().BeTrue();
        Eval("UFlags=9223372036854775808").Should().BeTrue();
        Eval("ShortFlags=-32768").Should().BeTrue();
        Eval("LongFlags=-9223372036854775808").Should().BeTrue();
        Eval("MetadataFlags=68").Should().BeTrue();

        // Non-overlapping Check: Read=1 on MultiAttrSignedSByteFlags (with ReadWrite=3 present, tests |= vs ^=)
        rootType.GetProperty("SFlags")!.SetValue((object)entity, Enum.ToObject(asm.GetType("DeepMutant.MultiAttrSignedSByteFlags")!, (sbyte)1));
        Eval("SFlags=1").Should().BeTrue();

        // Non-nullable value type with =null throws ArgumentException
        Action nonNullNull = () => build.Invoke(rootProv, new object[] { FilterParameters.From("NonNullNum=null") });
        nonNullNull.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // System.Uri not recursed
        Action sysUriNested = () => build.Invoke(rootProv, new object[] { FilterParameters.From("SysUri.AbsoluteUri=x") });
        sysUriNested.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // !NonNullNum~=1 returns null without Not(null)
        build.Invoke(rootProv, new object[] { FilterParameters.From("!NonNullNum~=1") }).Should().BeNull();

        // Exact InvalidOperationException type (not SwitchExpressionException) and message
        Action strRel = () => build.Invoke(rootProv, new object[] { FilterParameters.From("Text>a") });
        var strEx = strRel.Should().Throw<TargetInvocationException>().Which.InnerException;
        strEx.Should().NotBeNull();
        strEx!.GetType().Should().Be<InvalidOperationException>();
        strEx.Message.Should().Contain("Unsupported filter operator");

        Action boolRel = () => build.Invoke(rootProv, new object[] { FilterParameters.From("Flag>true") });
        var boolEx = boolRel.Should().Throw<TargetInvocationException>().Which.InnerException;
        boolEx.Should().NotBeNull();
        boolEx!.GetType().Should().Be<InvalidOperationException>();
        boolEx.Message.Should().Contain("Unsupported filter operator");

        // ArgumentOutOfRangeException ActualValue assertions
        var tooMany = FilterParameters.From(string.Join(",", Enumerable.Range(1, 21).Select(i => $"NonNullNum={i}")));
        Action tooManyAct = () => build.Invoke(rootProv, new object[] { tooMany });
        tooManyAct.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentOutOfRangeException>()
            .Which.ActualValue.Should().Be(21);

        var tooLongVal = FilterParameters.From("Text=" + new string('z', 1001));
        Action tooLongAct = () => build.Invoke(rootProv, new object[] { tooLongVal });
        tooLongAct.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentOutOfRangeException>()
            .Which.ActualValue.Should().Be(1001);

        // CaseAndCollision: exact-case "Name" must resolve to Name (not lowercase "name")
        var ccType = asm.GetType("DeepMutant.CaseAndCollision")!;
        var ccProvType = asm.GetType("DeepMutant.Generated.CaseAndCollisionFilterProvider")!;
        var ccProv = ccProvType.GetProperty("Instance")!.GetValue(null)!;
        var ccBuild = ccProvType.GetMethod("Build")!;
        dynamic ccItem = Activator.CreateInstance(ccType)!;
        ccItem.name = 1;
        ccItem.Name = 2;
        var ccExpr = (System.Linq.Expressions.LambdaExpression?)ccBuild.Invoke(ccProv, new object[] { FilterParameters.From("Name=2") });
        ((bool)ccExpr!.Compile().DynamicInvoke((object)ccItem)!).Should().BeTrue();
        var ccExprLower = (System.Linq.Expressions.LambdaExpression?)ccBuild.Invoke(ccProv, new object[] { FilterParameters.From("name=1") });
        ((bool)ccExprLower!.Compile().DynamicInvoke((object)ccItem)!).Should().BeTrue();

        // AliasPriority: non-alias "Id" in switch takes exact-case precedence over earlier alias "Id"
        var apType = asm.GetType("DeepMutant.AliasPriority")!;
        var apProvType = asm.GetType("DeepMutant.Generated.AliasPriorityFilterProvider")!;
        var apProv = apProvType.GetProperty("Instance")!.GetValue(null)!;
        var apBuild = apProvType.GetMethod("Build")!;
        dynamic apItem = Activator.CreateInstance(apType)!;
        apItem.Other = 99;
        apItem.Id = 5;
        var apExpr = (System.Linq.Expressions.LambdaExpression?)apBuild.Invoke(apProv, new object[] { FilterParameters.From("Id=5") });
        ((bool)apExpr!.Compile().DynamicInvoke((object)apItem)!).Should().BeTrue();
    }
}
