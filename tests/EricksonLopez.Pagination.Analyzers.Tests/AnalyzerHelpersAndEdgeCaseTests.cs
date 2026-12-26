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

public class AnalyzerHelpersAndEdgeCaseTests
{
    [Fact]
    public void AnalyzerHelpers_CoversNullAndBoundaryInputs()
    {
        AnalyzerHelpers.IsPaginationNamespace(null).Should().BeFalse();
        AnalyzerHelpers.IsPaginationMethod(null).Should().BeFalse();
        AnalyzerHelpers.IsKeysetBuilderType(null).Should().BeFalse();
        AnalyzerHelpers.IsCursorEncoderInterface(null).Should().BeFalse();
        AnalyzerHelpers.IsBase64CursorEncoderType(null).Should().BeFalse();
        AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(null).Should().BeFalse();
        AnalyzerHelpers.IsOrderedQueryableType(null).Should().BeFalse();

        var detached = SyntaxFactory.IdentifierName("q");
        AnalyzerHelpers.FindEnclosingExecutableRoot(detached).Should().BeNull();

        var src = @"
using System.Linq;
using EricksonLopez.Pagination.Abstractions;

namespace GlobalCheck {}

public class GlobalKeysetBuilder {}

namespace EricksonLopez.Pagination.Abstractions {
    public interface ICursorEncoder {}
}

namespace EricksonLopez.Pagination {
    public class Base64CursorEncoder : ICursorEncoder {}
    public class HmacCursorEncoder : ICursorEncoder {
        public static HmacCursorEncoder DevelopmentDefault { get; } = new();
        public static string OtherProp { get; } = string.Empty;
    }
    public class DapperKeysetBuilder {}
}

namespace EricksonLopez.PaginationOther {
    public class DapperKeysetBuilder {}
    public class Base64CursorEncoder {}
    public class HmacCursorEncoder {
        public static HmacCursorEncoder DevelopmentDefault { get; } = new();
    }
}

namespace Custom {
    public interface ICustomEncoder : EricksonLopez.Pagination.Abstractions.ICursorEncoder {}
    public class CustomEncoderImpl : ICustomEncoder {}
    public interface IOtherInterface {}
    public class CustomOrdered<T> : IOrderedQueryable<T> {
        public System.Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => null!;
        public IQueryProvider Provider => null!;
        public System.Collections.Generic.IEnumerator<T> GetEnumerator() => null!;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;
    }
    public class Host {
        public Host(IQueryable<string> q) {
            var x = q;
            AnalyzerHelpersCallTarget(x);
        }
        public static void AnalyzerHelpersCallTarget(IQueryable<string> q) { }
    }
}";
        var tree = CSharpSyntaxTree.ParseText(src);
        var refs = System.AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location));
        var comp = CSharpCompilation.Create("HelperAsm", new[] { tree }, refs);
        var model = comp.GetSemanticModel(tree);

        AnalyzerHelpers.IsPaginationNamespace(comp.GlobalNamespace).Should().BeFalse();
        var pagNs = comp.GetTypeByMetadataName("EricksonLopez.Pagination.Base64CursorEncoder")!.ContainingNamespace;
        var pagOtherNs = comp.GetTypeByMetadataName("EricksonLopez.PaginationOther.Base64CursorEncoder")!.ContainingNamespace;
        AnalyzerHelpers.IsPaginationNamespace(pagNs).Should().BeTrue();
        AnalyzerHelpers.IsPaginationNamespace(pagOtherNs).Should().BeFalse();

        AnalyzerHelpers.IsKeysetBuilderType(comp.GetTypeByMetadataName("GlobalKeysetBuilder")).Should().BeFalse();
        AnalyzerHelpers.IsKeysetBuilderType(comp.GetTypeByMetadataName("EricksonLopez.Pagination.DapperKeysetBuilder")).Should().BeTrue();
        AnalyzerHelpers.IsKeysetBuilderType(comp.GetTypeByMetadataName("EricksonLopez.PaginationOther.DapperKeysetBuilder")).Should().BeFalse();

        AnalyzerHelpers.IsCursorEncoderInterface(comp.GetTypeByMetadataName("Custom.ICustomEncoder")).Should().BeTrue();
        AnalyzerHelpers.IsCursorEncoderInterface(comp.GetTypeByMetadataName("Custom.CustomEncoderImpl")).Should().BeTrue();
        AnalyzerHelpers.IsCursorEncoderInterface(comp.GetTypeByMetadataName("Custom.IOtherInterface")).Should().BeFalse();

        AnalyzerHelpers.IsBase64CursorEncoderType(comp.GetTypeByMetadataName("EricksonLopez.Pagination.Base64CursorEncoder")).Should().BeTrue();
        AnalyzerHelpers.IsBase64CursorEncoderType(comp.GetTypeByMetadataName("EricksonLopez.PaginationOther.Base64CursorEncoder")).Should().BeFalse();

        var hmac = comp.GetTypeByMetadataName("EricksonLopez.Pagination.HmacCursorEncoder")!;
        AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(hmac.GetMembers("DevelopmentDefault").Single()).Should().BeTrue();
        AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(hmac.GetMembers("OtherProp").Single()).Should().BeFalse();
        var fakeHmac = comp.GetTypeByMetadataName("EricksonLopez.PaginationOther.HmacCursorEncoder")!;
        AnalyzerHelpers.IsHmacDevelopmentDefaultProperty(fakeHmac.GetMembers("DevelopmentDefault").Single()).Should().BeFalse();

        AnalyzerHelpers.IsOrderedQueryableType(comp.GetTypeByMetadataName("Custom.CustomOrdered`1")).Should().BeTrue();
        AnalyzerHelpers.IsOrderedQueryableType(comp.GetTypeByMetadataName("Custom.IOtherInterface")).Should().BeFalse();

        var ctorCall = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var ctorRoot = AnalyzerHelpers.FindEnclosingExecutableRoot(ctorCall);
        ctorRoot.Should().BeOfType<ConstructorDeclarationSyntax>();

        var varDecl = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().First();
        var localSym = (ILocalSymbol)model.GetDeclaredSymbol(varDecl)!;
        AnalyzerHelpers.FindLatestAssignedExpressionBefore(localSym, ctorCall.SpanStart, ctorCall, model, CancellationToken.None).Should().NotBeNull();
        AnalyzerHelpers.FindLatestAssignedExpressionBefore(localSym, ctorCall.SpanStart, detached, model, CancellationToken.None).Should().BeNull();
        AnalyzerHelpers.FindLatestIfElseAssignmentBefore(localSym, ctorCall.SpanStart, -1, detached, model, CancellationToken.None).Should().BeNull();
    }

    [Fact]
    public async Task PAG007_CoversExactBoundaryExtensionsPropertiesAnd21HopChain()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination
{
    public static class ExtraKeysetExt
    {
        public static KeysetBuilder WithExtra(this KeysetBuilder builder) => builder;
        public static System.Threading.Tasks.Task AsKeysetStreamAsync(this KeysetBuilder builder) => System.Threading.Tasks.Task.CompletedTask;
    }
}

namespace TestNamespace;

public class Holder
{
    public KeysetBuilder Builder { get; set; } = new();
}

public class TestClass
{
    public void TestMethod(IQueryable<string> query, Holder holder, bool cond)
    {
        // Pagination method unrelated to KeysetBuilder + KeysetBuilder extension returning Task
        query.OrderBy(x => x).ToPagedListAsync(new PaginationParameters());
        query.Keyset(new CursorPaginationParameters()).Ascending(x => x).AsKeysetStreamAsync();

        // Exactly 5 columns standalone Ascending -> NO PAG007
        query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x);

        // 6 columns standalone Ascending (not assigned via =) -> 1 PAG007
        query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x);

        // Assigned to var ks (6 columns) then ToCursorPagedListAsync -> 1 PAG007 on terminal line only
        var ks = query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x);
        ks.ToCursorPagedListAsync();

        // KeysetBuilder extension method + property access MemberAccessExpressionSyntax
        query.Keyset(new CursorPaginationParameters())
            .WithExtra()
            .Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x)
            .ToCursorPagedListAsync();

        holder.Builder.Ascending(x => x);

        // 22-hop split local chain -> safely hits depth > 20 guard without crashing
        var b0 = query.Keyset(new CursorPaginationParameters()).Ascending(x => x);
        var b1 = b0; var b2 = b1; var b3 = b2; var b4 = b3; var b5 = b4;
        var b6 = b5; var b7 = b6; var b8 = b7; var b9 = b8; var b10 = b9;
        var b11 = b10; var b12 = b11; var b13 = b12; var b14 = b13; var b15 = b14;
        var b16 = b15; var b17 = b16; var b18 = b17; var b19 = b18; var b20 = b19;
        var b21 = b20;
        b21.Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).Ascending(x => x).ToCursorPagedListAsync();
    }
}";
        var d1 = AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(34, 9, 35, 121).WithArguments("6");
        var d2 = AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(40, 9, 40, 36).WithArguments("6");
        var d3 = AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.Diagnostic("PAG007").WithSpan(43, 9, 46, 38).WithArguments("6");
        await AnalyzerTestVerifier<KeysetColumnCountAnalyzer>.VerifyAnalyzerAsync(code, d1, d2, d3);
    }

    [Fact]
    public async Task PAG006_CoversWithCursorEncoderExtensionChainDefaultConstNullAndObjectCreation()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public interface ICustomEncoder : ICursorEncoder {}
    public sealed class CustomHmacEncoder : ICustomEncoder {}
    public sealed class Base64CursorEncoder : ICursorEncoder {}
    public sealed class HmacCursorEncoder : ICursorEncoder
    {
        public static HmacCursorEncoder DevelopmentDefault { get; } = new();
    }
    public class KeysetBuilder<T>
    {
        public KeysetBuilder(IQueryable<T> q, CursorPaginationParameters p, ICursorEncoder? encoder = null) {}
        public KeysetBuilder<T> WithCursorEncoder(ICursorEncoder? encoder) => this;
        public System.Threading.Tasks.Task ToCursorPagedListAsync() => System.Threading.Tasks.Task.CompletedTask;
    }
    public class DerivedKeysetBuilder : KeysetBuilder {}
    public static class KeysetChainExt
    {
        public static KeysetBuilder WithExt(this KeysetBuilder b) => b;
        public static System.Threading.Tasks.Task ToCursorPagedListAsync(this KeysetBuilder b, ICustomEncoder? custom = null) => System.Threading.Tasks.Task.CompletedTask;
    }
}

namespace TestNamespace;

public class TestClass
{
    private static void TryGetKs(out KeysetBuilder ks) => ks = new KeysetBuilder();

    public void TestMethod(IQueryable<string> query, ICursorEncoder encoder, ICustomEncoder customEncoder, KeysetBuilder paramKs)
    {
        const ICursorEncoder? constNull = null;
        var b64Local = new Base64CursorEncoder();

        // Safe paths (no PAG006)
        query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder).WithExt().ToCursorPagedListAsync();
        new KeysetBuilder<string>(query, new CursorPaginationParameters(), encoder).ToCursorPagedListAsync();
        new KeysetBuilder<string>(query, new CursorPaginationParameters()).WithCursorEncoder(encoder).ToCursorPagedListAsync();
        query.Keyset(new CursorPaginationParameters()).ToCursorPagedListAsync(customEncoder);
        query.ToCursorPagedList(new CursorPaginationParameters(), encoder);

        // Insecure paths (report PAG006)
        query.ToCursorPagedListAsync(new CursorPaginationParameters(), default(ICursorEncoder));
        query.ToCursorPagedListAsync(new CursorPaginationParameters(), constNull);
        query.ToCursorPagedListAsync(new CursorPaginationParameters(), b64Local);
        query.ToCursorPagedList(new CursorPaginationParameters());
        new KeysetBuilder<string>(query, new CursorPaginationParameters()).ToCursorPagedListAsync();
        new KeysetBuilder<string>(query, new CursorPaginationParameters()).WithCursorEncoder(new Base64CursorEncoder()).ToCursorPagedListAsync();
        paramKs.ToCursorPagedListAsync();
        ((KeysetBuilder)new DerivedKeysetBuilder()).ToCursorPagedListAsync();
        TryGetKs(out var outKs);
        outKs.ToCursorPagedListAsync();

        var b0 = query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder);
        var b1 = b0; var b2 = b1; var b3 = b2; var b4 = b3; var b5 = b4;
        var b6 = b5; var b7 = b6; var b8 = b7; var b9 = b8; var b10 = b9;
        var b11 = b10; var b12 = b11; var b13 = b12; var b14 = b13; var b15 = b14;
        var b16 = b15; var b17 = b16; var b18 = b17; var b19 = b18; var b20 = b19;
        var b21 = b20;
        b21.ToCursorPagedListAsync();
    }
}";
        var d1 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(48, 9, 48, 96);
        var d2 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(49, 9, 49, 82);
        var d3 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(50, 9, 50, 81);
        var d4 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(51, 9, 51, 66);
        var d5 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(52, 9, 52, 100);
        var d6 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(53, 9, 53, 145);
        var d7 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(54, 9, 54, 41);
        var d8 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(55, 9, 55, 77);
        var d9 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(57, 9, 57, 39);
        var d10 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(65, 9, 65, 37);
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code, d1, d2, d3, d4, d5, d6, d7, d8, d9, d10);
    }

    [Fact]
    public async Task PAG004_PAG002_PAG003_PAG005_PAG008_CoverAllRemainingBranches()
    {
        // PAG004: method returning IOrderedQueryable without dot (GetOrdered().Keyset), depth > 20, IOrderedQueryable param
        var pag004Code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    private static IOrderedQueryable<string> GetOrdered(IQueryable<string> q) => q.OrderBy(x => x);

    public void TestMethod(IQueryable<string> q, IOrderedQueryable<string> orderedParam)
    {
        GetOrdered(q).Keyset(new CursorPaginationParameters());
        orderedParam.Keyset(new CursorPaginationParameters());

        IQueryable<string> l0 = q.OrderBy(x => x);
        var l1 = l0; var l2 = l1; var l3 = l2; var l4 = l3; var l5 = l4;
        var l6 = l5; var l7 = l6; var l8 = l7; var l9 = l8; var l10 = l9;
        var l11 = l10; var l12 = l11; var l13 = l12; var l14 = l13; var l15 = l14;
        var l16 = l15; var l17 = l16; var l18 = l17; var l19 = l18; var l20 = l19;
        var l21 = l20;
        l21.Keyset(new CursorPaginationParameters());
    }
}";
        await AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.VerifyAnalyzerAsync(
            pag004Code,
            AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.Diagnostic("PAG004").WithSpan(13, 23, 13, 29).WithArguments("OrderBy", "Keyset"),
            AnalyzerTestVerifier<OrderByBeforeCursorAnalyzer>.Diagnostic("PAG004").WithSpan(14, 22, 14, 28).WithArguments("OrderBy", "Keyset"));

        // PAG002: static extension call style Enumerable.Where, if-ordered/else-unordered (true && false on &&), accessor/local function/lambda, switch/catch/ternary
        var pag002Code = @"
using System;
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public System.Threading.Tasks.Task<object> PropAccessor(IQueryable<string> q)
    {
        return LocalFn();
        System.Threading.Tasks.Task<object> LocalFn()
        {
            Func<System.Threading.Tasks.Task<object>> act = () => System.Linq.Queryable.Where(q.OrderBy(x => x), x => true).ToPagedListAsync(new PaginationParameters());
            return act();
        }
    }

    public void ConditionalMixed(IQueryable<string> q, bool flag)
    {
        var x = q;
        if (flag)
        {
            x = q.OrderBy(s => s);
        }
        else
        {
            x = q.Where(s => s.Length > 0);
        }
        x.ToPagedListAsync(new PaginationParameters());

        var y = flag ? q.OrderBy(s => s) : q.Where(s => s.Length > 0);
        switch (flag)
        {
            case true:
                y = q.Where(s => true);
                break;
        }
        try
        {
            y = q;
        }
        catch (Exception)
        {
            y = q.OrderBy(s => s);
        }
        y.ToPagedListAsync(new PaginationParameters());

        System.Linq.Enumerable.Where(q.ToArray(), s => true).ToPagedListAsync(new PaginationParameters());
    }
}";
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(
            pag002Code,
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(31, 11, 31, 27),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(48, 11, 48, 27),
            AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG002").WithSpan(50, 62, 50, 78));

        // PAG005: legacy generated type suppresses + PublishAot whitespace/case-insensitive + sync ToCursorPagedList
        var pag005Legacy = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination.Generated
{
    public static class CursorDecoderServiceCollectionExtensions {}
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> q) => q.ToCursorPagedList(new CursorPaginationParameters());
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(
            pag005Legacy,
            new Dictionary<string, string> { ["build_property.PublishAot"] = " TRUE " });

        var pag005Sync = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> q) => q.ToCursorPagedList(new CursorPaginationParameters());
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(
            pag005Sync,
            new Dictionary<string, string> { ["build_property.PublishAot"] = " TRUE " },
            AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.Diagnostic("PAG005").WithSpan(9, 55, 9, 72));

        // PAG008: safe types, implicit conversion, nested generic object creation
        var pag008Code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class Base64CursorEncoder : ICursorEncoder {}
    public class HmacCursorEncoder : ICursorEncoder
    {
        public static HmacCursorEncoder SafeDefault { get; } = new();
    }
}

namespace TestNamespace;

public class Outer<T> {}
public class Box<T> {}
public class Plain {}

public class TestClass
{
    public void TestMethod(object obj)
    {
        var a = default(string);
        var b = obj is string;
        var c = (string)obj;
        var p = new Plain();
        var b2 = new Box<int>();
        var s = HmacCursorEncoder.SafeDefault;
        var g = new Outer<Box<EricksonLopez.Pagination.Base64CursorEncoder>>();
    }
}";
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(
            pag008Code,
            AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008").WithSpan(29, 17, 29, 79).WithArguments("Base64CursorEncoder"));
    }
}
