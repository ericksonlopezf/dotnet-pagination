// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public class MutantKillerTests
{
    [Fact]
    public void AnalyzerHelpers_BoundarySpansNamespacesAndInterfaces_KillAllHelperMutants()
    {
        var src = @"
using System.Linq;
using System.Collections.Generic;
using EricksonLopez.Pagination.Abstractions;

namespace ThirdParty
{
    public class KeysetBuilder {}
    public interface ICursorEncoder {}
    public class FakeEncoderImpl : ICursorEncoder {}
    public interface IOrderedMongoQueryable<T> : IQueryable<T> {}
    public class MongoOrderedHost<T> : IOrderedMongoQueryable<T>
    {
        public System.Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => null!;
        public IQueryProvider Provider => null!;
        public IEnumerator<T> GetEnumerator() => null!;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;
    }
}

namespace EricksonLopez.Pagination.Abstractions
{
    public interface ICursorEncoder {}
}

namespace FlowTest
{
    public class Host
    {
        public void Run(IQueryable<string> q, bool flag)
        {
            var x = q;
            x = q.OrderBy(s => s);
            if (flag)
            {
                x = q;
            }
            else
            {
                x = q.Where(s => true);
            }
            Call(x);
        }

        private static void Call(IQueryable<string> q) {}
    }
}";
        var tree = CSharpSyntaxTree.ParseText(src);
        var refs = System.AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location));
        var comp = CSharpCompilation.Create("HelperBoundaryAsm", new[] { tree }, refs);
        var model = comp.GetSemanticModel(tree);

        // id=23: KeysetBuilder in non-pagination namespace still returns true via type.Name == "KeysetBuilder"
        AnalyzerHelpers.IsKeysetBuilderType(comp.GetTypeByMetadataName("ThirdParty.KeysetBuilder")).Should().BeTrue();

        // id=35: ICursorEncoder interface in wrong namespace returns false
        AnalyzerHelpers.IsCursorEncoderInterface(comp.GetTypeByMetadataName("ThirdParty.FakeEncoderImpl")).Should().BeFalse();

        // id=73: IOrderedMongoQueryable implemented as an interface on a class
        AnalyzerHelpers.IsOrderedQueryableType(comp.GetTypeByMetadataName("ThirdParty.MongoOrderedHost`1")).Should().BeTrue();

        var root = tree.GetRoot();
        var decl = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single();
        var assign = root.DescendantNodes().OfType<AssignmentExpressionSyntax>().First();
        var ifStmt = root.DescendantNodes().OfType<IfStatementSyntax>().Single();
        var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Last();
        var localSym = (ILocalSymbol)model.GetDeclaredSymbol(decl)!;

        // id=92: exact boundary declarator.Span.End <= beforeSpanStart
        AnalyzerHelpers.FindLatestAssignedExpressionBefore(localSym, decl.Span.End, call, model, CancellationToken.None).Should().NotBeNull();
        AnalyzerHelpers.FindLatestAssignedExpressionBefore(localSym, decl.Span.End - 1, call, model, CancellationToken.None).Should().BeNull();

        // id=100: exact boundary assignment.Span.End <= beforeSpanStart
        var atAssignEnd = AnalyzerHelpers.FindLatestAssignedExpressionBefore(localSym, assign.Span.End, call, model, CancellationToken.None);
        atAssignEnd.Should().NotBeNull();
        atAssignEnd!.ToString().Should().Contain("OrderBy");

        // id=119, id=121: exact boundaries on FindLatestIfElseAssignmentBefore
        AnalyzerHelpers.FindLatestIfElseAssignmentBefore(localSym, ifStmt.Span.End + 1, ifStmt.SpanStart, call, model, CancellationToken.None).Should().BeNull();
        AnalyzerHelpers.FindLatestIfElseAssignmentBefore(localSym, ifStmt.Span.End + 1, ifStmt.SpanStart - 1, call, model, CancellationToken.None).Should().NotBeNull();
        AnalyzerHelpers.FindLatestIfElseAssignmentBefore(localSym, ifStmt.Span.End, -1, call, model, CancellationToken.None).Should().BeNull();
    }

    [Fact]
    public async Task PAG005_OtherPaginationMethodWithPublishAot_DoesNotReportPAG005()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IOrderedQueryable<string> query)
    {
        var paged = query.ToPagedListAsync(new PaginationParameters());
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(
            code,
            new Dictionary<string, string> { ["build_property.PublishAot"] = "true" });
    }

    [Fact]
    public async Task PAG004_Exact20HopsCircularLocalWrapperPropertyAndExplicitTypedLocal_CoverAllMutants()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class QueryWrapper
{
    public IQueryable<string> Items { get; set; } = null!;
}

public static class WrapperOrderExt
{
    public static QueryWrapper OrderBy(this QueryWrapper w) => w;
}

public class TestClass
{
    public void TestMethod(IQueryable<string> q, QueryWrapper wrapper)
    {
        // id=680: MemberAccessExpressionSyntax traversing to OrderBy()
        wrapper.OrderBy().Items.Keyset(new CursorPaginationParameters());

        // id=687: explicit IQueryable<string> local (not IOrderedQueryable) with OrderByDescending -> reports with 'OrderByDescending'
        IQueryable<string> explicitLocal = q.OrderByDescending(x => x);
        explicitLocal.Keyset(new CursorPaginationParameters());

        // id=658: circular reassignment without OrderBy -> must NOT report PAG004 (and must not return true on visited)
        var circ = q.Where(x => true);
        circ = circ.Where(x => x.Length > 0);
        circ.Keyset(new CursorPaginationParameters());

        // id=652: exact 20 hops -> depth == 20 IS traversed -> MUST report PAG004
        IQueryable<string> h0 = q.OrderBy(x => x);
        var h1 = h0; var h2 = h1; var h3 = h2; var h4 = h3; var h5 = h4;
        var h6 = h5; var h7 = h6; var h8 = h7; var h9 = h8; var h10 = h9;
        var h11 = h10; var h12 = h11; var h13 = h12; var h14 = h13; var h15 = h14;
        var h16 = h15; var h17 = h16; var h18 = h17; var h19 = h18;
        h19.Keyset(new CursorPaginationParameters());
    }
}";
        await AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.VerifyAnalyzerAsync(
            code,
            AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.Diagnostic("PAG004").WithSpan(22, 33, 22, 39).WithArguments("OrderBy", "Keyset"),
            AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.Diagnostic("PAG004").WithSpan(26, 23, 26, 29).WithArguments("OrderByDescending", "Keyset"),
            AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.Diagnostic("PAG004").WithSpan(39, 13, 39, 19).WithArguments("OrderBy", "Keyset"));
    }

    [Fact]
    public async Task PAG002_CoversStringEnumerableGenericBoxWrapperPropDynamicOrdersIfElseReassignmentAnd20Hops()
    {
        var code = @"
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination
{
    public class DapperKeysetBuilder : IEnumerable<string>
    {
        public IEnumerator<string> GetEnumerator() => Enumerable.Empty<string>().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class GenericNonEnumerableBox<T> : IEquatable<GenericNonEnumerableBox<T>>
    {
        public bool Equals(GenericNonEnumerableBox<T>? other) => false;
    }

    public static class ExtraMockPaginationExt
    {
        public static void ToPagedListAsync(this DapperKeysetBuilder b, PaginationParameters p) { }
        public static void ToCursorPagedListAsync(this DapperKeysetBuilder b, CursorPaginationParameters p) { }
        public static void ToPagedListAsync(this string s, PaginationParameters p) { }
        public static void ToPagedListAsync(this GenericNonEnumerableBox<int> b, PaginationParameters p) { }
    }
}

namespace TestNamespace;

public class QueryBox
{
    public IQueryable<string> Items { get; set; } = null!;
}

public static class BoxOrderExt
{
    public static QueryBox OrderBy(this QueryBox b) => b;
    public static IQueryable<T> UnorderedStatic<T>(IQueryable<T> q) => q;
    public static IQueryable<T> OrderByDescending<T>(this IQueryable<T> q, int dummy) => q;
    public static IQueryable<T> ThenBy<T>(this IQueryable<T> q, int dummy) => q;
    public static IQueryable<T> ThenByDescending<T>(this IQueryable<T> q, int dummy) => q;
    public static IQueryable<T> Keyset<T>(this IQueryable<T> q) => q;
}

public class TestClass
{
    public void TestMethod(IQueryable<string> query, QueryBox box, DapperKeysetBuilder dapperKs, bool flag, bool outerFlag)
    {
        // id=515: DapperKeysetBuilder implementing IEnumerable<string> returns early without PAG002 or PAG003
        dapperKs.ToPagedListAsync(new PaginationParameters());
        dapperKs.ToCursorPagedListAsync(new CursorPaginationParameters());

        // id=525: string implements IEnumerable<char> but SpecialType.System_String is excluded -> NO PAG002
        ""abc"".ToPagedListAsync(new PaginationParameters());

        // id=533: GenericNonEnumerableBox implements generic IEquatable<T> (not IEnumerable<T>) -> NO PAG002
        new GenericNonEnumerableBox<int>().ToPagedListAsync(new PaginationParameters());

        // id=587, 588, 589, 593: methods returning IQueryable<T> (not IOrderedQueryable<T> / KeysetBuilder) hitting HasOrderMethodInChain line 168
        query.OrderByDescending(1).ToPagedListAsync(new PaginationParameters());
        query.ThenBy(1).ToPagedListAsync(new PaginationParameters());
        query.ThenByDescending(1).ToPagedListAsync(new PaginationParameters());
        BoxOrderExt.Keyset(query).ToPagedListAsync(new PaginationParameters());

        // id=599: static non-extension method taking ordered query and returning unordered -> MUST report PAG002
        BoxOrderExt.UnorderedStatic(query.OrderBy(x => x)).ToPagedListAsync(new PaginationParameters());

        // id=609: MemberAccessExpressionSyntax traversing through .Items to OrderBy()
        box.OrderBy().Items.ToPagedListAsync(new PaginationParameters());

        // id=565: self-reassigned unordered local triggers !visited.Add -> MUST report PAG002
        var circ = query.Where(x => true);
        circ = circ.Where(x => x.Length > 0);
        circ.ToPagedListAsync(new PaginationParameters());

        // id=614: ordered if/else BEFORE reassignment to unordered -> MUST report PAG002
        IQueryable<string> qReassigned;
        if (flag)
            qReassigned = query.OrderBy(x => x);
        else
            qReassigned = query.OrderByDescending(x => x);
        qReassigned = query.Where(x => x.Length > 0);
        qReassigned.ToPagedListAsync(new PaginationParameters());

        // id=117: if/else AFTER invocation site must NOT satisfy earlier call -> MUST report PAG002
        var qAfter = query.Where(x => true);
        qAfter.ToPagedListAsync(new PaginationParameters());
        if (flag)
            qAfter = query.OrderBy(x => x);
        else
            qAfter = query.OrderByDescending(x => x);

        // id=127: nested if/else inside outer if before call outside outer if -> MUST report PAG002
        var qNested = query;
        if (outerFlag)
        {
            if (flag)
                qNested = query.OrderBy(x => x);
            else
                qNested = query.OrderByDescending(x => x);
        }
        qNested.ToPagedListAsync(new PaginationParameters());

        // id=128: if/else where else branch does NOT assign q -> MUST report PAG002
        var qHalf = query;
        if (flag)
            qHalf = query.OrderBy(x => x);
        else
        {
            var dummy = 1;
        }
        qHalf.ToPagedListAsync(new PaginationParameters());

        // id=144, 146, 151: nested inside outer if -> assignment & call in SAME inner if -> NO PAG002
        if (outerFlag)
        {
            if (flag)
            {
                var qInside = query;
                qInside = query.OrderBy(x => x);
                qInside.ToPagedListAsync(new PaginationParameters());
            }
        }

        // id=559: exact 20-hop local chain -> NO PAG002
        IQueryable<string> m0 = query.OrderBy(x => x);
        var m1 = m0; var m2 = m1; var m3 = m2; var m4 = m3; var m5 = m4;
        var m6 = m5; var m7 = m6; var m8 = m7; var m9 = m8; var m10 = m9;
        var m11 = m10; var m12 = m11; var m13 = m12; var m14 = m13; var m15 = m14;
        var m16 = m15; var m17 = m16; var m18 = m17; var m19 = m18;
        m19.ToPagedListAsync(new PaginationParameters());

        // id=619: IfBranch is 1 hop deeper (depth 21) while ElseBranch is depth 20 -> MUST report PAG002
        IQueryable<string> subIf = query.OrderBy(x => x);
        IQueryable<string> eIf0;
        if (flag)
            eIf0 = subIf;
        else
            eIf0 = query.OrderByDescending(x => x);
        var eIf1 = eIf0; var eIf2 = eIf1; var eIf3 = eIf2; var eIf4 = eIf3; var eIf5 = eIf4;
        var eIf6 = eIf5; var eIf7 = eIf6; var eIf8 = eIf7; var eIf9 = eIf8; var eIf10 = eIf9;
        var eIf11 = eIf10; var eIf12 = eIf11; var eIf13 = eIf12; var eIf14 = eIf13; var eIf15 = eIf14;
        var eIf16 = eIf15; var eIf17 = eIf16; var eIf18 = eIf17; var eIf19 = eIf18;
        eIf19.ToPagedListAsync(new PaginationParameters());

        // id=620: ElseBranch is 1 hop deeper (depth 21) while IfBranch is depth 20 -> MUST report PAG002
        IQueryable<string> subElse = query.OrderByDescending(x => x);
        IQueryable<string> eElse0;
        if (flag)
            eElse0 = query.OrderBy(x => x);
        else
            eElse0 = subElse;
        var eElse1 = eElse0; var eElse2 = eElse1; var eElse3 = eElse2; var eElse4 = eElse3; var eElse5 = eElse4;
        var eElse6 = eElse5; var eElse7 = eElse6; var eElse8 = eElse7; var eElse9 = eElse8; var eElse10 = eElse9;
        var eElse11 = eElse10; var eElse12 = eElse11; var eElse13 = eElse12; var eElse14 = eElse13; var eElse15 = eElse14;
        var eElse16 = eElse15; var eElse17 = eElse16; var eElse18 = eElse17; var eElse19 = eElse18;
        eElse19.ToPagedListAsync(new PaginationParameters());

        // id=565: shared local visited in both if and else hits !visited.Add(expression)
        IQueryable<string> qSharedSrc = query.OrderBy(x => x);
        IQueryable<string> qShared;
        if (flag) qShared = qSharedSrc;
        else qShared = qSharedSrc;
        qShared.ToPagedListAsync(new PaginationParameters());
    }
}";
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(
            code,
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(68, 60, 68, 76),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(76, 14, 76, 30),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(85, 21, 85, 37),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(89, 16, 89, 32),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(104, 17, 104, 33),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(114, 15, 114, 31),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(146, 15, 146, 31),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(159, 17, 159, 33),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(166, 17, 166, 33));
    }

    [Fact]
    public async Task PAG007_CoversDynamicChainsStaticExtensionsStandaloneDescending20HopsAndPropertyAccess()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination
{
    public class DapperKeysetBuilder
    {
        public DapperKeysetBuilder SelfProp => this;
        public DapperKeysetBuilder Ascending(System.Linq.Expressions.Expression<System.Func<string, string>> expr) => this;
        public System.Threading.Tasks.Task ToCursorPagedListAsync() => System.Threading.Tasks.Task.CompletedTask;
    }

    public static class KeysetStaticExt
    {
        public static DapperKeysetBuilder Keyset(this IQueryable<string> q, int dummy) => new DapperKeysetBuilder();
        public static System.Threading.Tasks.Task AsKeysetStreamAsync(this KeysetBuilder b) => System.Threading.Tasks.Task.CompletedTask;
    }
}

namespace ThirdParty
{
    public static class ThirdPartyKeysetExt
    {
        public static void CustomThirdPartyEnd(this EricksonLopez.Pagination.KeysetBuilder b) { }
    }
}

namespace TestNamespace;

using ThirdParty;

public class TestClass
{
    public void TestMethod(IQueryable<string> query, dynamic dyn)
    {
        // id=382: standalone 6-column Descending chain (no ToCursorPagedListAsync) -> 1 PAG007
        query.Keyset(new CursorPaginationParameters())
            .Descending(x => x).Descending(x => x).Descending(x => x)
            .Descending(x => x).Descending(x => x).Descending(x => x);

        // id=403: 6-column chain ending in third-party extension method -> MUST report 1 PAG007 on 6th Ascending
        query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .CustomThirdPartyEnd();

        // id=411, 415, 416: static extension call style on KeysetBuilder -> 1 PAG007
        KeysetStaticExt.AsKeysetStreamAsync(
            query.Keyset(new CursorPaginationParameters())
                .Ascending(x => x).Ascending(x => x).Ascending(x => x)
                .Ascending(x => x).Ascending(x => x).Ascending(x => x));

        // id=473: MemberAccessExpressionSyntax (.SelfProp) inside 6-column chain -> 1 PAG007
        query.Keyset(1)
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .SelfProp
            .ToCursorPagedListAsync();

        // id=437: exact 20-hop local chain -> MUST report PAG007
        var k0 = query.Keyset(new CursorPaginationParameters()).Ascending(x => x);
        var k1 = k0; var k2 = k1; var k3 = k2; var k4 = k3; var k5 = k4;
        var k6 = k5; var k7 = k6; var k8 = k7; var k9 = k8; var k10 = k9;
        var k11 = k10; var k12 = k11; var k13 = k12; var k14 = k13; var k15 = k14;
        var k16 = k15; var k17 = k16; var k18 = k17; var k19 = k18;
        k19.Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).ToCursorPagedListAsync();

        // id=387, 400, 417..434, 450, 459, 468, 471: dynamic (symbol == null) chains covering all method names + break on Keyset
        dyn.Keyset().Ascending(""a"").Descending(""b"").Ascending(""c"").Descending(""d"").Ascending(""e"").WithTenant(""t"").SortBy(""s"").Ascending(""f"").ToCursorPagedListAsync();
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").ToCursorPagedList();
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").AsKeysetStreamAsync();
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").PartitionByKeysetAsync();

        // Non-keyset dynamic method after 6 columns -> NOT a keyset call
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").OtherEnd();

        // id=471: Ascending BEFORE Keyset + only 5 Ascending AFTER Keyset -> must NOT report PAG007
        dyn.Ascending(""pre"").Keyset().Ascending(""1"").Ascending(""2"").Ascending(""3"").Ascending(""4"").Ascending(""5"").ToCursorPagedListAsync();

        // id=382: assigned 6-column Descending chain -> reports PAG007 ONLY on ksDesc.ToCursorPagedListAsync()
        var ksDesc = query.Keyset(new CursorPaginationParameters())
            .Descending(x => x).Descending(x => x).Descending(x => x)
            .Descending(x => x).Descending(x => x).Descending(x => x);
        ksDesc.ToCursorPagedListAsync();

        // id=416: reduced extension method AsKeysetStreamAsync on 6-column chain -> reports PAG007 on Ascending #6 (not AsKeysetStreamAsync)
        query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .AsKeysetStreamAsync();

        // id=427, 429, 430: outermost dynamic Descending, WithTenant, SortBy
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").Descending(""g"");
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").WithTenant(""t"");
        dyn.Keyset().Ascending(""a"").Ascending(""b"").Ascending(""c"").Ascending(""d"").Ascending(""e"").Ascending(""f"").SortBy(""s"");
    }
}";
        await AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.VerifyAnalyzerAsync(
            code,
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(38, 9, 40, 70).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(43, 9, 45, 67).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(50, 13, 52, 71).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(55, 9, 57, 67).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(55, 9, 59, 38).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(67, 9, 67, 127).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(70, 9, 70, 166).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(71, 9, 71, 131).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(72, 9, 72, 133).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(73, 9, 73, 136).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(76, 9, 76, 111).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(85, 9, 85, 40).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(88, 9, 90, 67).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(94, 9, 94, 127).WithArguments("7"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(95, 9, 95, 127).WithArguments("6"),
            AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(96, 9, 96, 123).WithArguments("6"));
    }

    [Fact]
    public async Task PAG006_CoversExtensionReceiverStaticFactoriesConversionDefaultStructAnd20Hops()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public struct StructEncoder : ICursorEncoder {}

    public class DapperKeysetBuilder
    {
        public DapperKeysetBuilder(ICursorEncoder? encoder = null) {}
        public static implicit operator KeysetBuilder(DapperKeysetBuilder d) => new KeysetBuilder();
    }

    public static class KeysetFactory
    {
        public static KeysetBuilder Create() => new KeysetBuilder();
        public static KeysetBuilder Create(IQueryable<string> q) => new KeysetBuilder();
        public static KeysetBuilder StripEncoder(KeysetBuilder b) => new KeysetBuilder();
        public static void ToCursorPagedListAsync() {}
        public static void ToCursorPagedListAsync(KeysetBuilder b) {}
        public static DapperKeysetBuilder Keyset(this IQueryable<string> q, int dummy, ICursorEncoder? cursorEncoder = null) => new DapperKeysetBuilder(cursorEncoder);
        public static System.Threading.Tasks.Task ToCursorPagedListAsync(this DapperKeysetBuilder b) => System.Threading.Tasks.Task.CompletedTask;
        public static bool IsKeysetBuilderExtTest() => true;
    }

    public static class StructCursorExt
    {
        public static System.Threading.Tasks.Task ToCursorPagedListAsync(this IQueryable<string> q, CursorPaginationParameters p, StructEncoder encoder) => System.Threading.Tasks.Task.CompletedTask;
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query, ICursorEncoder encoder)
    {
        // id=184..190: extension method ToCursorPagedListAsync(this DapperKeysetBuilder) with secure encoder on Keyset -> NO PAG006
        query.Keyset(1, cursorEncoder: encoder).ToCursorPagedListAsync();

        // id=191: 0-arg static pagination method -> receiverOp is null -> MUST report PAG006 (without crashing on receiverOp.Type)
        KeysetFactory.ToCursorPagedListAsync();

        // id=214: default(StructEncoder) hits IDefaultValueOperation -> MUST report PAG006
        query.ToCursorPagedListAsync(new CursorPaginationParameters(), default(StructEncoder));

        // id=240: double conversion wrapping DapperKeysetBuilder chain with encoder -> NO PAG006
        ((KeysetBuilder)(object)query.Keyset(1, cursorEncoder: encoder)).ToCursorPagedListAsync();

        // id=184, 186: 1-arg static non-extension ToCursorPagedListAsync(KeysetBuilder) -> MUST report PAG006
        KeysetFactory.ToCursorPagedListAsync(query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder));

        // id=257: 1-arg static non-extension StripEncoder(secureBuilder) -> MUST report PAG006
        KeysetFactory.StripEncoder(query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder)).ToCursorPagedListAsync();

        // id=255, 259: 0-arg & 1-arg static factory returning KeysetBuilder without encoder -> MUST report PAG006 without crashing
        KeysetFactory.Create().ToCursorPagedListAsync();
        KeysetFactory.Create(query).ToCursorPagedListAsync();

        // id=233: exact 20-hop local chain with secure encoder -> NO PAG006
        var s0 = query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder);
        var s1 = s0; var s2 = s1; var s3 = s2; var s4 = s3; var s5 = s4;
        var s6 = s5; var s7 = s6; var s8 = s7; var s9 = s8; var s10 = s9;
        var s11 = s10; var s12 = s11; var s13 = s12; var s14 = s13; var s15 = s14;
        var s16 = s15; var s17 = s16; var s18 = s17; var s19 = s18;
        s19.ToCursorPagedListAsync();
    }
}";
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(
            code,
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(44, 9, 44, 47),
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(47, 9, 47, 95),
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(53, 9, 53, 117),
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(56, 9, 56, 132),
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(59, 9, 59, 56),
            AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(60, 9, 60, 61));
    }
}
