// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace EricksonLopez.Pagination.SourceGenerators.Tests;

public class EquatableAndEdgeCaseTests
{
    private static CSharpCompilation CreateCompilation(string userSource, string assemblyName = "SourceGenEdgeAsm")
    {
        var fullSource = "using System;\nusing EricksonLopez.Pagination.Abstractions;\n" + userSource;
        var tree = CSharpSyntaxTree.ParseText(fullSource);
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .Concat(new[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(IFilterProvider<>).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(GenerateFilterProviderAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(FilterExpressionExtensions).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location)
            });

        return CSharpCompilation.Create(
            assemblyName,
            new[] { tree },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Fact]
    public void EquatableArray_CoversAllEqualityHashingIndexingAndEnumerationPaths()
    {
        var empty = EquatableArray<int>.Empty;
        var fromDefaultImmutable = new EquatableArray<int>(default);
        EquatableArray<int> defaultStruct = default;

        empty.Length.Should().Be(0);
        fromDefaultImmutable.Length.Should().Be(0);
        defaultStruct.Length.Should().Be(0);
        Action indexEmpty = () => { _ = fromDefaultImmutable[0]; };
        indexEmpty.Should().Throw<IndexOutOfRangeException>();
        empty.AsImmutableArray().IsEmpty.Should().BeTrue();
        defaultStruct.AsImmutableArray().IsEmpty.Should().BeTrue();
        empty.Equals(fromDefaultImmutable).Should().BeTrue();
        empty.Equals(defaultStruct).Should().BeTrue();
        (empty == defaultStruct).Should().BeTrue();
        (empty != defaultStruct).Should().BeFalse();

        var a1 = new EquatableArray<int>(ImmutableArray.Create(10, 20, 30));
        var a2 = new EquatableArray<int>(ImmutableArray.Create(10, 20, 30));
        var diffLen = new EquatableArray<int>(ImmutableArray.Create(10, 20));
        var diffLast = new EquatableArray<int>(ImmutableArray.Create(10, 20, 99));
        var diffOrder = new EquatableArray<int>(ImmutableArray.Create(30, 20, 10));

        a1.Length.Should().Be(3);
        a1[0].Should().Be(10);
        a1[1].Should().Be(20);
        a1[2].Should().Be(30);

        a1.Equals(a2).Should().BeTrue();
        a1.Equals(diffLen).Should().BeFalse();
        a1.Equals(diffLast).Should().BeFalse();
        a1.Equals(diffOrder).Should().BeFalse();

        (a1 == a2).Should().BeTrue();
        (a1 != a2).Should().BeFalse();
        (a1 == diffLast).Should().BeFalse();
        (a1 != diffLast).Should().BeTrue();

        a1.Equals((object)a2).Should().BeTrue();
        a1.Equals((object)diffLast).Should().BeFalse();
        a1.Equals((object?)null).Should().BeFalse();
        a1.Equals("not-an-array").Should().BeFalse();

        a1.GetHashCode().Should().Be(a2.GetHashCode());
        a1.GetHashCode().Should().NotBe(diffOrder.GetHashCode());
        a1.GetHashCode().Should().NotBe(diffLen.GetHashCode());
        empty.GetHashCode().Should().Be(17);
        var exactSeq = new EquatableArray<int>(ImmutableArray.Create(1, 2));
        exactSeq.GetHashCode().Should().Be(unchecked((((17 * 31) + 1) * 31) + 2));

        var structItems = new List<int>();
        foreach (var item in a1)
            structItems.Add(item);
        structItems.Should().Equal(10, 20, 30);

        var genericItems = new List<int>();
        using (var genEnum = ((IEnumerable<int>)a1).GetEnumerator())
        {
            while (genEnum.MoveNext())
                genericItems.Add(genEnum.Current);
        }
        genericItems.Should().Equal(10, 20, 30);

        var nonGenericItems = new List<object?>();
        var nonGenEnum = ((IEnumerable)a1).GetEnumerator();
        while (nonGenEnum.MoveNext())
            nonGenericItems.Add(nonGenEnum.Current);
        nonGenericItems.Should().Equal(10, 20, 30);
    }

    [Fact]
    public void CursorDecoder_InternalModels_CoverAllEqualityAndHashCodeBranches()
    {
        var method = typeof(CursorDecoderGenerator).GetNestedType("DiagnosticLocationModel", BindingFlags.NonPublic);
        var modelType = typeof(CursorDecoderGenerator).GetNestedType("CursorKeyTypeModel", BindingFlags.NonPublic);
        var kindEnum = typeof(CursorDecoderGenerator).GetNestedType("CursorDecoderKind", BindingFlags.NonPublic);

        method.Should().NotBeNull();
        modelType.Should().NotBeNull();
        kindEnum.Should().NotBeNull();

        object loc1 = Activator.CreateInstance(method!, "fileA.cs", 10, 5, 1, 2, 1, 7)!;
        object locSame = Activator.CreateInstance(method!, "fileA.cs", 10, 5, 1, 2, 1, 7)!;
        loc1.Equals(locSame).Should().BeTrue();
        loc1.Equals("wrong").Should().BeFalse();
        loc1.Equals((object?)null).Should().BeFalse();
        int expectedLocHash = StringComparer.Ordinal.GetHashCode("fileA.cs");
        expectedLocHash = unchecked((expectedLocHash * 31) + 10);
        expectedLocHash = unchecked((expectedLocHash * 31) + 5);
        expectedLocHash = unchecked((expectedLocHash * 31) + 1);
        expectedLocHash = unchecked((expectedLocHash * 31) + 2);
        expectedLocHash = unchecked((expectedLocHash * 31) + 1);
        expectedLocHash = unchecked((expectedLocHash * 31) + 7);
        loc1!.GetHashCode().Should().Be(expectedLocHash);
        loc1.GetHashCode().Should().Be(locSame.GetHashCode());

        object[] locDiffs =
        {
            Activator.CreateInstance(method!, "fileB.cs", 10, 5, 1, 2, 1, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 11, 5, 1, 2, 1, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 10, 6, 1, 2, 1, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 10, 5, 2, 2, 1, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 10, 5, 1, 3, 1, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 10, 5, 1, 2, 2, 7)!,
            Activator.CreateInstance(method!, "fileA.cs", 10, 5, 1, 2, 1, 8)!
        };
        foreach (var diff in locDiffs)
        {
            loc1.Equals(diff).Should().BeFalse();
            loc1.GetHashCode().Should().NotBe(diff.GetHashCode());
        }

        var toLoc = method!.GetMethod("ToLocation")!.Invoke(loc1, null) as Location;
        toLoc.Should().NotBeNull();
        toLoc!.GetLineSpan().Path.Should().Be("fileA.cs");

        object kindParse = Enum.ToObject(kindEnum!, 2);
        object kindEnumVal = Enum.ToObject(kindEnum!, 1);
        object km1 = Activator.CreateInstance(modelType!, "global::Ns.Key", "Key", kindParse, loc1)!;
        object kmSame = Activator.CreateInstance(modelType!, "global::Ns.Key", "Key", kindParse, locSame)!;
        object kmNoLoc = Activator.CreateInstance(modelType!, "global::Ns.Key", "Key", kindParse, null)!;

        km1.Equals(kmSame).Should().BeTrue();
        km1.Equals("wrong").Should().BeFalse();
        km1.Equals((object?)null).Should().BeFalse();
        int expectedKmHash = StringComparer.Ordinal.GetHashCode("global::Ns.Key");
        expectedKmHash = unchecked((expectedKmHash * 31) + StringComparer.Ordinal.GetHashCode("Key"));
        expectedKmHash = unchecked((expectedKmHash * 31) + 2);
        expectedKmHash = unchecked((expectedKmHash * 31) + loc1.GetHashCode());
        km1!.GetHashCode().Should().Be(expectedKmHash);
        km1.GetHashCode().Should().Be(kmSame.GetHashCode());
        kmNoLoc.GetHashCode().Should().NotBe(km1.GetHashCode());

        object[] kmDiffs =
        {
            Activator.CreateInstance(modelType!, "global::Ns.Other", "Key", kindParse, loc1)!,
            Activator.CreateInstance(modelType!, "global::Ns.Key", "OtherShort", kindParse, loc1)!,
            Activator.CreateInstance(modelType!, "global::Ns.Key", "Key", kindEnumVal, loc1)!,
            kmNoLoc
        };
        foreach (var diff in kmDiffs)
        {
            km1.Equals(diff).Should().BeFalse();
            km1.GetHashCode().Should().NotBe(diff.GetHashCode());
        }
    }

    [Fact]
    public void FilterProvider_InternalModels_CoverAllEqualityAndHashCodeBranches()
    {
        var propModelType = typeof(FilterProviderGenerator).GetNestedType("FilterPropertyModel", BindingFlags.NonPublic)!;
        var targetModelType = typeof(FilterProviderGenerator).GetNestedType("FilterTargetModel", BindingFlags.NonPublic)!;
        var valueKindType = typeof(FilterProviderGenerator).GetNestedType("FilterValueKind", BindingFlags.NonPublic)!;

        object kindInt = Enum.ToObject(valueKindType, 7);
        object kindStr = Enum.ToObject(valueKindType, 0);

        object p1 = Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", false, 0UL, false, true)!;
        object pSame = Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", false, 0UL, false, true)!;
        p1.Equals(pSame).Should().BeTrue();
        p1.Equals("x").Should().BeFalse();
        p1.Equals((object?)null).Should().BeFalse();
        p1!.GetHashCode().Should().Be(pSame.GetHashCode());

        object pAllTrue = Activator.CreateInstance(propModelType, "Acc", "AliasKey", true, kindInt, true, true, "global::Ns.E", true, 7UL, true, true)!;
        int expectedPropHash = StringComparer.Ordinal.GetHashCode("Acc");
        expectedPropHash = unchecked((expectedPropHash * 31) + StringComparer.Ordinal.GetHashCode("AliasKey"));
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + 7);
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + StringComparer.Ordinal.GetHashCode("global::Ns.E"));
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + 7UL.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        expectedPropHash = unchecked((expectedPropHash * 31) + true.GetHashCode());
        pAllTrue!.GetHashCode().Should().Be(expectedPropHash);

        object[] pDiffs =
        {
            Activator.CreateInstance(propModelType, "Other", "Name", false, kindInt, false, false, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Alias", false, kindInt, false, false, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", true, kindInt, false, false, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindStr, false, false, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, true, false, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, true, "int", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "long", false, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", true, 0UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", false, 3UL, false, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", false, 0UL, true, true)!,
            Activator.CreateInstance(propModelType, "Name", "Name", false, kindInt, false, false, "int", false, 0UL, false, false)!
        };
        foreach (var diff in pDiffs)
        {
            p1.Equals(diff).Should().BeFalse();
            p1.GetHashCode().Should().NotBe(diff.GetHashCode());
        }

        var eqArrayType = typeof(EquatableArray<>).MakeGenericType(propModelType);
        var immCreate = typeof(ImmutableArray).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Create" && m.IsGenericMethod && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsGenericParameter)
            .MakeGenericMethod(propModelType);
        var immP1 = immCreate.Invoke(null, new[] { p1 })!;
        var immP2 = immCreate.Invoke(null, new[] { pDiffs[0] })!;
        object eqProps1 = Activator.CreateInstance(eqArrayType, immP1)!;
        object eqProps2 = Activator.CreateInstance(eqArrayType, immP2)!;

        object t1 = Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!;
        object tSame = Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!;
        t1.Equals(tSame).Should().BeTrue();
        t1.Equals(123).Should().BeFalse();
        t1.Equals((object?)null).Should().BeFalse();
        t1!.GetHashCode().Should().Be(tSame.GetHashCode());

        object tAllTrue = Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "<T>", " where T : class", "Ns_Ent_1_FilterProvider.g.cs", true, eqProps1)!;
        int expectedTargetHash = StringComparer.Ordinal.GetHashCode("Ns");
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("Ns.Generated"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("Ent"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("global::Ns.Ent"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("EntFilterProvider"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("<T>"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode(" where T : class"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + StringComparer.Ordinal.GetHashCode("Ns_Ent_1_FilterProvider.g.cs"));
        expectedTargetHash = unchecked((expectedTargetHash * 31) + true.GetHashCode());
        expectedTargetHash = unchecked((expectedTargetHash * 31) + eqProps1.GetHashCode());
        tAllTrue!.GetHashCode().Should().Be(expectedTargetHash);

        object[] tDiffs =
        {
            Activator.CreateInstance(targetModelType, "Ns2", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns2.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent2", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent2", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "Ent2FilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "<T>", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", " where T : class", "Ns_Ent_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Other_FilterProvider.g.cs", false, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", true, eqProps1)!,
            Activator.CreateInstance(targetModelType, "Ns", "Ns.Generated", "Ent", "global::Ns.Ent", "EntFilterProvider", "", "", "Ns_Ent_FilterProvider.g.cs", false, eqProps2)!
        };
        foreach (var diff in tDiffs)
        {
            t1.Equals(diff).Should().BeFalse();
            t1.GetHashCode().Should().NotBe(diff.GetHashCode());
        }
    }

    [Fact]
    public void CursorDecoderGenerator_CoversAllPrimitivesAdaptersMethodsNegativesAndRuntimeExecution()
    {
        var sharedAbstractions = @"
namespace EricksonLopez.Pagination.Abstractions {
    public interface ICursorEncoder {}
    public interface ICursorDecoderRegistry {}
}
namespace EricksonLopez.Pagination {
    public class CursorPaginationParameters { public string? After; public string? Before; }
    public class InMemoryCursorDecoderRegistry : EricksonLopez.Pagination.Abstractions.ICursorDecoderRegistry {
        private readonly System.Collections.Generic.Dictionary<System.Type, System.Delegate> _map = new();
        public void Register<T>(System.Func<string, T> decoder) => _map[typeof(T)] = decoder;
        public System.Func<string, T>? GetDecoder<T>() => _map.TryGetValue(typeof(T), out var d) ? (System.Func<string, T>)d : null;
    }
    public static class CursorPaginationParametersExtensions {
        public static T DecodeAfter<T>(this CursorPaginationParameters p) => default!;
        public static T DecodeBefore<T>(this CursorPaginationParameters p) => default!;
        public static System.Threading.Tasks.ValueTask<T> DecodeAfterAsync<T>(this CursorPaginationParameters p) => default;
        public static System.Threading.Tasks.ValueTask<T> DecodeBeforeAsync<T>(this CursorPaginationParameters p) => default;
        public static T? DecodeAfterReference<T>(this CursorPaginationParameters p) where T : class => default;
        public static T? DecodeBeforeReference<T>(this CursorPaginationParameters p) where T : class => default;
        public static System.Threading.Tasks.ValueTask<T?> DecodeAfterReferenceAsync<T>(this CursorPaginationParameters p) where T : class => default;
        public static System.Threading.Tasks.ValueTask<T?> DecodeBeforeReferenceAsync<T>(this CursorPaginationParameters p) where T : class => default;
        public static void ExtraFourArgs<A, B, C, D>(this CursorPaginationParameters p) {}
    }
    public static class CursorPagedListExtensions {
        public static void ToCursorPagedListAsync<T, TKey>(this object q) {}
        public static void ToCursorPagedList<T, TKey>(this object q) {}
    }
    public class NonExtensionHost {
        public void ToCursorPagedListAsync<TKey>() {}
    }
}
namespace EricksonLopez.Pagination.Dapper {
    public static class DbConnectionCursorExtensions {
        public static void ToCursorPagedListAsync<T, TKey>(this object q) {}
    }
}
namespace EricksonLopez.Pagination.EntityFrameworkCore {
    public class KeysetBuilder<T> {
        public KeysetBuilder<T> Descending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public static class KeysetStreamingExtensions {
        public static void AsKeysetStreamAsync<T, TKey>(this object q) {}
    }
    public static class KeysetPartitioningExtensions {
        public static void PartitionByKeysetAsync<T, TKey>(this object q) {}
    }
}
namespace EricksonLopez.Pagination.LinqToDB {
    public class KeysetBuilder<T> {
        public KeysetBuilder<T> Descending<TKey>(System.Linq.Expressions.Expression<System.Func<T, TKey>> s) => this;
    }
    public static class QueryableCursorProjectionExtensions {
        public static void ToCursorPagedListAsync<T, TKey, TProj>(this object q) {}
    }
}
namespace EricksonLopez.Pagination.MongoDB {
    public static class FindFluentPaginationExtensions {
        public static void ToCursorPagedListAsync<T, TKey>(this object q) {}
    }
    public static class MongoObjectIdPaginationExtensions {
        public static void ToCursorPagedListAsync<T, TKey>(this object q) {}
    }
}
namespace Microsoft.Extensions.DependencyInjection {
    public interface IServiceCollection {
        void Add(object item);
    }
    public static class ServiceCollectionServiceExtensions {
        public static IServiceCollection AddSingleton<TService>(this IServiceCollection services, TService impl) where TService : class {
            services.Add(impl);
            return services;
        }
    }
}
";
        var allPrimitivesSource = sharedAbstractions + @"
namespace PrimTest {
    using EricksonLopez.Pagination;
    public class Runner {
        public void Run<TUnbound>(CursorPaginationParameters p) where TUnbound : struct {
            p.DecodeAfter<bool>();
            p.DecodeAfter<byte>();
            p.DecodeAfter<short>();
            p.DecodeAfter<int>();
            p.DecodeAfter<uint>();
            p.DecodeAfter<long>();
            p.DecodeAfter<ulong>();
            p.DecodeAfter<float>();
            p.DecodeAfter<double>();
            p.DecodeAfter<decimal>();
            p.DecodeAfter<string>();
            p.DecodeAfter<System.DateTime>();
            p.DecodeAfter<System.Guid>();
            p.DecodeAfter<System.DateTimeOffset>();
            p.DecodeAfter<System.TimeSpan>();
            p.DecodeAfter<System.DateOnly>();
            p.DecodeAfter<System.TimeOnly>();
            p.DecodeAfter<TUnbound>();
            p.DecodeAfter<TUnbound?>();
            p.ExtraFourArgs<int, string, double, decimal>();
            new NonExtensionHost().ToCursorPagedListAsync<System.IO.FileInfo>();
        }
    }
}";
        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location) &&
                        !(a.GetName().Name?.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal) ?? false))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>();

        var primComp = CSharpCompilation.Create("EricksonLopez.Pagination", new[] { CSharpSyntaxTree.ParseText(allPrimitivesSource) }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var primDriver = CSharpGeneratorDriver.Create(new CursorDecoderGenerator()).RunGenerators(primComp);
        var primGen = primDriver.GetRunResult().GeneratedTrees.Single().ToString();
        primGen.ReplaceLineEndings("\n").Should().Be(GeneratorTestSnippets.ExpectedEmptyRegistry.ReplaceLineEndings("\n"));

        // Custom types across every adapter, method variant, TryParse, Parse, SpanParsable, Enum + duplicate + runtime compile & invoke
        var customSource = sharedAbstractions + @"
namespace FakeNs {
    public interface IParsable<T> {}
    public class FakeMethodExt {
        public static void DecodeAfter<T>(EricksonLopez.Pagination.CursorPaginationParameters p) {}
        public static void Ascending<T>(object o) {}
    }
}
namespace CustomKeys {
    using EricksonLopez.Pagination;
    public enum ColorKind { Red, Blue }
    public class RefKeyA { public static RefKeyA Parse(string s) => new() { Val = s }; public string Val = string.Empty; }
    public class RefKeyB { public static RefKeyB Parse(string s) => new() { Val = s }; public string Val = string.Empty; }
    public class TryKey {
        public int Code;
        public static bool TryParse(string s, System.IFormatProvider? p, out TryKey result) {
            if (int.TryParse(s, out var c)) { result = new TryKey { Code = c }; return true; }
            result = null!;
            return false;
        }
    }
    public class FormatParseKey {
        public string Raw = string.Empty;
        public static FormatParseKey Parse(string s, System.IFormatProvider? p) => new() { Raw = s };
    }
    public class SpanParsableKey : System.ISpanParsable<SpanParsableKey> {
        public string Raw = string.Empty;
        public static SpanParsableKey Parse(System.ReadOnlySpan<char> s, System.IFormatProvider? p) => new() { Raw = s.ToString() };
        public static bool TryParse(System.ReadOnlySpan<char> s, System.IFormatProvider? p, out SpanParsableKey result) { result = new() { Raw = s.ToString() }; return true; }
        public static SpanParsableKey Parse(string s, System.IFormatProvider? p) => new() { Raw = s };
        public static bool TryParse(string? s, System.IFormatProvider? p, out SpanParsableKey result) { result = new() { Raw = s ?? string.Empty }; return true; }
    }
    public class MyServices : Microsoft.Extensions.DependencyInjection.IServiceCollection {
        public object? Registered;
        public void Add(object item) => Registered = item;
    }
    public class Usage {
        public void Call(CursorPaginationParameters p) {
            p.DecodeAfter<TryKey>();
            p.DecodeAfter<TryKey>();
            p.DecodeBefore<FormatParseKey>();
            p.DecodeAfterAsync<ColorKind>();
            p.DecodeBeforeAsync<SpanParsableKey>();
            p.DecodeAfterReference<RefKeyA>();
            p.DecodeBeforeReference<RefKeyB>();
            p.DecodeAfterReferenceAsync<RefKeyA>();
            p.DecodeBeforeReferenceAsync<RefKeyB>();
            new object().ToCursorPagedListAsync<Usage, TryKey>();
            new object().ToCursorPagedList<Usage, TryKey>();
            FakeNs.FakeMethodExt.DecodeAfter<RefKeyA>(p);
            FakeNs.FakeMethodExt.Ascending<RefKeyA>(p);
        }
    }
}";
        var customComp = CSharpCompilation.Create("EricksonLopez.Pagination", new[] { CSharpSyntaxTree.ParseText(customSource) }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver customDriver = CSharpGeneratorDriver.Create(new CursorDecoderGenerator());
        customDriver.RunGeneratorsAndUpdateCompilation(customComp, out var outComp, out var genDiags);
        genDiags.Should().BeEmpty();
        outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        using var ms = new System.IO.MemoryStream();
        var emit = outComp.Emit(ms);
        emit.Success.Should().BeTrue(string.Join("; ", emit.Diagnostics));

        var asm = Assembly.Load(ms.ToArray());
        var factoryType = asm.GetType("EricksonLopez.Pagination.Generated.CursorDecoderRegistryFactory")!;
        var sharedReg = factoryType.GetProperty("SharedRegistry")!.GetValue(null)!;
        var createdReg = factoryType.GetMethod("CreateRegistry")!.Invoke(null, null)!;
        var myServices = Activator.CreateInstance(asm.GetType("CustomKeys.MyServices")!)!;
        factoryType.GetMethod("AddAotCursorDecoders")!.Invoke(null, new[] { myServices });
        asm.GetType("CustomKeys.MyServices")!.GetField("Registered")!.GetValue(myServices).Should().BeSameAs(sharedReg);

        var getDecoderMethod = createdReg.GetType().GetMethod("GetDecoder")!;

        // Enum decoder (case-insensitive + invalid throws)
        var colorType = asm.GetType("CustomKeys.ColorKind")!;
        var enumDec = (Delegate)getDecoderMethod.MakeGenericMethod(colorType).Invoke(createdReg, null)!;
        enumDec.DynamicInvoke("blue").Should().Be(Enum.Parse(colorType, "Blue"));
        Action badEnum = () => enumDec.DynamicInvoke("Green");
        badEnum.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // TryParseWithFormatProvider decoder (valid + invalid FormatException with message)
        var tryKeyType = asm.GetType("CustomKeys.TryKey")!;
        var tryDec = (Delegate)getDecoderMethod.MakeGenericMethod(tryKeyType).Invoke(createdReg, null)!;
        var parsedTry = tryDec.DynamicInvoke("42")!;
        tryKeyType.GetField("Code")!.GetValue(parsedTry).Should().Be(42);
        Action badTry = () => tryDec.DynamicInvoke("not-an-int");
        badTry.Should().Throw<TargetInvocationException>().WithInnerException<FormatException>()
            .WithMessage("Cannot parse 'not-an-int' as global::CustomKeys.TryKey");

        // ParseWithFormatProvider & ISpanParsable
        var fmtType = asm.GetType("CustomKeys.FormatParseKey")!;
        var fmtDec = (Delegate)getDecoderMethod.MakeGenericMethod(fmtType).Invoke(createdReg, null)!;
        fmtType.GetField("Raw")!.GetValue(fmtDec.DynamicInvoke("hello")!).Should().Be("hello");

        var spanType = asm.GetType("CustomKeys.SpanParsableKey")!;
        var spanDec = (Delegate)getDecoderMethod.MakeGenericMethod(spanType).Invoke(createdReg, null)!;
        spanType.GetField("Raw")!.GetValue(spanDec.DynamicInvoke("world")!).Should().Be("world");

        // ParseStringOnly
        var refAType = asm.GetType("CustomKeys.RefKeyA")!;
        var refADec = (Delegate)getDecoderMethod.MakeGenericMethod(refAType).Invoke(createdReg, null)!;
        refAType.GetField("Val")!.GetValue(refADec.DynamicInvoke("abc")!).Should().Be("abc");

        // Remaining adapters + KeysetBuilder Descending
        var adapterUsage = sharedAbstractions + @"
namespace Adapters {
    using EricksonLopez.Pagination.Dapper;
    using EricksonLopez.Pagination.EntityFrameworkCore;
    using EricksonLopez.Pagination.LinqToDB;
    using EricksonLopez.Pagination.MongoDB;
    public class K1 { public static K1 Parse(string s) => new(); }
    public class K2 { public static K2 Parse(string s) => new(); }
    public class K3 { public static K3 Parse(string s) => new(); }
    public class K4 { public static K4 Parse(string s) => new(); }
    public class K5 { public static K5 Parse(string s) => new(); }
    public class K6 { public static K6 Parse(string s) => new(); }
    public class E { public K1 Id1 { get; set; } = new(); public K2 Id2 { get; set; } = new(); }
    public class Run {
        public void Go(EricksonLopez.Pagination.EntityFrameworkCore.KeysetBuilder<E> ef, EricksonLopez.Pagination.LinqToDB.KeysetBuilder<E> l2db, object o) {
            ef.Descending(x => x.Id1);
            l2db.Descending(x => x.Id2);
            DbConnectionCursorExtensions.ToCursorPagedListAsync<E, K3>(o);
            KeysetStreamingExtensions.AsKeysetStreamAsync<E, K4>(o);
            KeysetPartitioningExtensions.PartitionByKeysetAsync<E, K5>(o);
            QueryableCursorProjectionExtensions.ToCursorPagedListAsync<E, E, K6>(o);
            FindFluentPaginationExtensions.ToCursorPagedListAsync<E, K1>(o);
            MongoObjectIdPaginationExtensions.ToCursorPagedListAsync<E, K2>(o);
        }
    }
}";
        foreach (var asmName in new[]
        {
            "EricksonLopez.Pagination.Dapper",
            "EricksonLopez.Pagination.EntityFrameworkCore",
            "EricksonLopez.Pagination.LinqToDB",
            "EricksonLopez.Pagination.MongoDB"
        })
        {
            var c = CSharpCompilation.Create(asmName, new[] { CSharpSyntaxTree.ParseText(adapterUsage) }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var d = CSharpGeneratorDriver.Create(new CursorDecoderGenerator()).RunGenerators(c);
            d.GetRunResult().Diagnostics.Should().BeEmpty();
            var g = d.GetRunResult().GeneratedTrees.Single().ToString();
            g.Should().Contain("Register<global::Adapters.K");
        }

        // Incremental caching with PAG001 Unsupported key type
        var unsupportedSrc = sharedAbstractions + @"
namespace BadKeyNs {
    using EricksonLopez.Pagination;
    public class InstanceParseOnly { public InstanceParseOnly Parse(string s) => this; }
    public class PrivateTryParse { private static bool TryParse(string s, System.IFormatProvider? p, out PrivateTryParse r) { r = new(); return true; } }
    public class WrongRetTryParse { public static int TryParse(string s, System.IFormatProvider? p, out WrongRetTryParse r) { r = new(); return 1; } }
    public class NonOutTryParse { public static bool TryParse(string s, System.IFormatProvider? p, WrongRetTryParse r) => false; }
    public class WrongProviderParse { public static WrongProviderParse Parse(string s, string other) => new(); }
    public class WrongArgParse { public static WrongArgParse Parse(int n) => new(); }
    public class FakeParsable : BadKeyNs.FakeIParsable<FakeParsable> {}
    public interface FakeIParsable<T> {}
    public class Caller {
        public void M(EricksonLopez.Pagination.CursorPaginationParameters p) {
            p.DecodeAfter<InstanceParseOnly>();
            p.DecodeAfter<PrivateTryParse>();
            p.DecodeAfter<WrongRetTryParse>();
            p.DecodeAfter<NonOutTryParse>();
            p.DecodeAfter<WrongProviderParse>();
            p.DecodeAfter<WrongArgParse>();
            p.DecodeAfter<FakeParsable>();
        }
    }
}";
        var t1 = CSharpSyntaxTree.ParseText(unsupportedSrc);
        var uComp1 = CSharpCompilation.Create("EricksonLopez.Pagination", new[] { t1 }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver uDriver = CSharpGeneratorDriver.Create(new[] { new CursorDecoderGenerator().AsSourceGenerator() }, driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));
        uDriver = uDriver.RunGenerators(uComp1);
        uDriver.GetRunResult().Diagnostics.Should().HaveCount(7);
        uDriver.GetRunResult().Diagnostics.Should().AllSatisfy(d => d.Id.Should().Be("PAG001"));

        var t2 = CSharpSyntaxTree.ParseText(unsupportedSrc + "\n// trailing comment\n");
        uDriver = uDriver.RunGenerators(uComp1.ReplaceSyntaxTree(t1, t2));
        var reasons = uDriver.GetRunResult().Results[0].TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        reasons.Should().OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void FilterProviderGenerator_CoversConstraintsPartialVisibilityDepthAndAll21Types()
    {
        var source = @"
using System;
namespace AdvancedFilter;

public interface ICategory { string Name { get; set; } }

public class Level3 { public int Leaf { get; set; } }
public class Level2 {
    [Filterable]
    public Level3 Level3 { get; set; } = new();
    public Level3 DisallowedNested { get; set; } = new();
}
public class Level3Plus : Level3 {
    public DeepLevel4 TooDeep { get; set; } = new();
}
public class DeepLevel4 { public int NeverReached { get; set; } }

public class BaseVis {
    public string BaseProp { get; set; } = string.Empty;
    public virtual string HiddenProp { get; set; } = ""base"";
}

[GenerateFilterProvider]
public partial class FullMatrix : BaseVis
{
    [Filterable]
    public new string HiddenProp { get; set; } = ""derived"";
    public static string IgnoredStatic { get; set; } = string.Empty;
    private string IgnoredPrivate { get; set; } = string.Empty;
    public string IgnoredWriteOnly { private get; set; } = string.Empty;
    public string this[int i] => string.Empty;
    public Uri? IgnoredSystemClass { get; set; }

    [Filterable]
    public char Code { get; set; }
    [Filterable]
    public char? NullCode { get; set; }
    [Filterable]
    public sbyte SByteVal { get; set; }
    [Filterable]
    public ushort UShortVal { get; set; }
    [Filterable]
    public uint UIntVal { get; set; }
    [Filterable]
    public long LongVal { get; set; }
    [Filterable]
    public ulong ULongVal { get; set; }
    [Filterable]
    public UnsignedFlags UFlags { get; set; }
    [Filterable(""ctor_alias"")]
    public int CtorAliased { get; set; }
    [Filterable(""   "")]
    public int BlankAlias { get; set; }
    [Filterable(Name = ""nested_alias"")]
    public Level2 Nested { get; set; } = new();
    [Filterable]
    public Level3Plus DepthCheck { get; set; } = new();
    [Filterable]
    public ICategory? CatInterface { get; set; }
}

public partial class FullMatrix { }

[Flags]
public enum UnsignedFlags : ulong
{
    None = 0,
    Read = 1,
    Exec = 4
}

[GenerateFilterProvider]
public class EmptyEntity { }

[GenerateFilterProvider]
public class GenericConstraints<TStruct, TUnmanaged, TNotNull, TCmp>
    where TStruct : struct
    where TUnmanaged : unmanaged
    where TNotNull : notnull
    where TCmp : IComparable<TCmp>
{
    public int Key { get; set; }
}

[GenerateFilterProvider]
public class ExplicitAttrEntity
{
    public int Value { get; set; }
}
";
        var compilation = CreateCompilation(source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputComp, out var diagnostics);

        diagnostics.Should().BeEmpty();
        outputComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        using var ms = new System.IO.MemoryStream();
        var emit = outputComp.Emit(ms);
        emit.Success.Should().BeTrue(string.Join("; ", emit.Diagnostics));

        var asm = Assembly.Load(ms.ToArray());

        // 1. EmptyEntity
        var emptyProvType = asm.GetType("AdvancedFilter.Generated.EmptyEntityFilterProvider")!;
        var emptyProv = emptyProvType.GetProperty("Instance")!.GetValue(null)!;
        var emptyBuild = emptyProvType.GetMethod("Build")!;
        Action emptyThrow = () => emptyBuild.Invoke(emptyProv, new object[] { FilterParameters.From("Anything=1") });
        emptyThrow.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
        emptyBuild.Invoke(emptyProv, new object[] { FilterParameters.Empty }).Should().BeNull();

        // 2. GenericConstraints compilation + instantiation
        var genClosed = asm.GetType("AdvancedFilter.Generated.GenericConstraintsFilterProvider`4")!
            .MakeGenericType(typeof(int), typeof(byte), typeof(string), typeof(int));
        genClosed.GetProperty("Instance")!.GetValue(null).Should().NotBeNull();

        // 3. FullMatrix runtime checks
        var fmType = asm.GetType("AdvancedFilter.FullMatrix")!;
        var provType = asm.GetType("AdvancedFilter.Generated.FullMatrixFilterProvider")!;
        var prov = provType.GetProperty("Instance")!.GetValue(null)!;
        var build = provType.GetMethod("Build")!;

        dynamic item = Activator.CreateInstance(fmType)!;
        item.Code = 'Z';
        item.NullCode = 'Q';
        item.SByteVal = (sbyte)-5;
        item.UShortVal = (ushort)120;
        item.UIntVal = 400u;
        item.LongVal = -9000L;
        item.ULongVal = 99999UL;
        item.CtorAliased = 77;
        item.BlankAlias = 11;
        fmType.GetProperty("UFlags")!.SetValue((object)item, Enum.ToObject(asm.GetType("AdvancedFilter.UnsignedFlags")!, 5UL));
        item.Nested.Level3.Leaf = 888;
        item.DepthCheck.Leaf = 12;

        bool Eval(string expr)
        {
            var lambda = (System.Linq.Expressions.LambdaExpression?)build.Invoke(prov, new object[] { FilterParameters.From(expr) });
            lambda.Should().NotBeNull();
            return (bool)lambda!.Compile().DynamicInvoke((object)item)!;
        }

        // Exact primitive / char / signed & unsigned numeric / enum / depth-3 / alias matches
        Eval("Code=Z,NullCode=Q,SByteVal=-5,UShortVal=120,UIntVal=400,LongVal=-9000,ULongVal=99999").Should().BeTrue();
        Eval("ctor_alias=77,BlankAlias=11,nested_alias.Level3.Leaf=888,Nested.Level3.Leaf=888,UFlags=5").Should().BeTrue();
        Eval("Code>A,Code<a,NullCode>=Q,SByteVal<-1,UShortVal<=120,UIntVal!=1,LongVal<0,ULongVal>1").Should().BeTrue();
        Eval("!Code=A").Should().BeTrue();

        // Empty segments & string ops on non-string return null
        build.Invoke(prov, new object[] { FilterParameters.From(" , | , ") }).Should().BeNull();
        build.Invoke(prov, new object[] { FilterParameters.From("Code~=Z") }).Should().BeNull();
        build.Invoke(prov, new object[] { FilterParameters.From("!Code=Z") }).Should().NotBeNull();

        // Error boundaries:
        Action badChar = () => build.Invoke(prov, new object[] { FilterParameters.From("Code=ZZ") });
        badChar.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action badUFlags = () => build.Invoke(prov, new object[] { FilterParameters.From("UFlags=2") });
        badUFlags.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action badInt = () => build.Invoke(prov, new object[] { FilterParameters.From("UShortVal=abc") });
        badInt.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action badNullOp = () => build.Invoke(prov, new object[] { FilterParameters.From("NullCode>null") });
        badNullOp.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action longField = () => build.Invoke(prov, new object[] { FilterParameters.From(new string('a', 129) + "=1") });
        longField.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action longSeg = () => build.Invoke(prov, new object[] { FilterParameters.From(new string('a', 101) + ".b=1") });
        longSeg.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>();

        Action tooDeep = () => build.Invoke(prov, new object[] { FilterParameters.From("DepthCheck.TooDeep.NeverReached.Leaf=1") });
        tooDeep.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>();

        Action emptySeg = () => build.Invoke(prov, new object[] { FilterParameters.From("Nested..Leaf=1") });
        emptySeg.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action longVal = () => build.Invoke(prov, new object[] { FilterParameters.From("HiddenProp=" + new string('x', 1001)) });
        longVal.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentOutOfRangeException>();

        Action disallowedStatic = () => build.Invoke(prov, new object[] { FilterParameters.From("IgnoredStatic=1") });
        disallowedStatic.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action disallowedNested = () => build.Invoke(prov, new object[] { FilterParameters.From("Nested.DisallowedNested.Leaf=1") });
        disallowedNested.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // Exact boundaries: 20 clauses, 1000-char value, 128-char field, 100-char segment, signed flags, relational on Bool/String
        var exact20 = string.Join(",", Enumerable.Range(1, 20).Select(i => $"LongVal!={i}"));
        Eval(exact20).Should().BeTrue();
        Eval("HiddenProp=" + new string('x', 1000)).Should().BeFalse();
        Eval("hiddenprop=derived").Should().BeTrue();

        Action exact128 = () => build.Invoke(prov, new object[] { FilterParameters.From(new string('a', 64) + "." + new string('b', 63) + "=1") });
        exact128.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>()
            .Which.Message.Should().Contain("not found");

        Action exact100Seg = () => build.Invoke(prov, new object[] { FilterParameters.From(new string('a', 100) + ".b=1") });
        exact100Seg.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>()
            .Which.Message.Should().Contain("not found");

        Action strRelational = () => build.Invoke(prov, new object[] { FilterParameters.From("HiddenProp>a") });
        strRelational.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>();

        Action uflagsRelational = () => build.Invoke(prov, new object[] { FilterParameters.From("UFlags>1") });
        uflagsRelational.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>();

        // ExplicitAttrEntity: nested filtering without [Filterable] on any property throws InvalidOperationException
        var expProvType = asm.GetType("AdvancedFilter.Generated.ExplicitAttrEntityFilterProvider")!;
        var expProv = expProvType.GetProperty("Instance")!.GetValue(null)!;
        var expBuild = expProvType.GetMethod("Build")!;
        Action nestedForbidden = () => expBuild.Invoke(expProv, new object[] { FilterParameters.From("A.B=1") });
        nestedForbidden.Should().Throw<TargetInvocationException>().WithInnerException<InvalidOperationException>();
    }
}
