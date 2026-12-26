// Copyright © Erickson Lopez. MIT License.
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public class PAG006Tests
{
    [Fact]
    public async Task ToCursorPagedListAsync_WithoutEncoder_ReportsPAG006()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination
{
    public static class Extensions 
    {
        public static System.Threading.Tasks.Task ToCursorPagedListAsync(this IQueryable<string> query) => null!;
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync();
    }
}";
        var expected = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(19, 21, 19, 51);
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithExplicitHmacEncoder_DoesNotReportPAG006()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public sealed class HmacCursorEncoder : ICursorEncoder
    {
        public static HmacCursorEncoder DevelopmentDefault { get; } = new();
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query, ICursorEncoder encoder)
    {
        var p1 = query.ToCursorPagedListAsync(new CursorPaginationParameters(), encoder);
        var p2 = query.ToCursorPagedListAsync(new CursorPaginationParameters(), new HmacCursorEncoder());
        var p3 = query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder)
            .Ascending(x => x)
            .ToCursorPagedListAsync();

        var ks = query.Keyset(new CursorPaginationParameters(), cursorEncoder: encoder);
        var p4 = ks.Ascending(x => x).ToCursorPagedListAsync();
    }
}";
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithNullOrInsecureEncoder_ReportsPAG006()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public sealed class Base64CursorEncoder : ICursorEncoder {}
    public sealed class HmacCursorEncoder : ICursorEncoder
    {
        public static HmacCursorEncoder DevelopmentDefault { get; } = new();
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var p1 = query.ToCursorPagedListAsync(new CursorPaginationParameters(), null);
        var p2 = query.ToCursorPagedListAsync(new CursorPaginationParameters(), new Base64CursorEncoder());
        var p3 = query.ToCursorPagedListAsync(new CursorPaginationParameters(), HmacCursorEncoder.DevelopmentDefault);
        var p4 = query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x)
            .ToCursorPagedListAsync();
    }
}";
        var d1 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(21, 18, 21, 86);
        var d2 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(22, 18, 22, 107);
        var d3 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(23, 18, 23, 118);
        var d4 = AnalyzerTestVerifier<CursorSecurityAnalyzer>.Diagnostic("PAG006").WithSpan(24, 18, 26, 38);
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code, d1, d2, d3, d4);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_OtherNamespace_DoesNotReport()
    {
        var code = @"

namespace OtherNamespace
{
    public static class Extensions 
    {
        public static System.Threading.Tasks.Task ToCursorPagedListAsync(this System.Linq.IQueryable<string> query) => null!;
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(System.Linq.IQueryable<string> query)
    {
        var paged = OtherNamespace.Extensions.ToCursorPagedListAsync(query);
    }
}";
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public async Task OtherMethod_DoesNotReport()
    {
        var code = @"

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(System.Linq.IQueryable<string> query)
    {
        var list = System.Linq.Enumerable.ToList(query);
    }
}";
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public async Task ToPagedListAsync_Invocation_DoesNotReportPAG006()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace EricksonLopez.Pagination
{
    public static class Extensions 
    {
        public static System.Threading.Tasks.Task ToPagedListAsync(this IQueryable<string> query) => null!;
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToPagedListAsync();
    }
}";
        await AnalyzerTestVerifier<CursorSecurityAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public void DiagnosticDescriptor_HasExpectedProperties()
    {
        var analyzer = new CursorSecurityAnalyzer();
        var rule = analyzer.SupportedDiagnostics[0];

        rule.Id.Should().Be("PAG006");
        rule.Title.ToString().Should().Be("Insecure Default Cursor Encoder");
        rule.MessageFormat.ToString().Should().Be("Ensure a secure ICursorEncoder (like HmacCursorEncoder) is configured. Base64CursorEncoder is insecure and can allow cursor tampering.");
        rule.Description.ToString().Should().Be("By default, cursor pagination uses an insecure Base64 encoder. You must explicitly configure HmacCursorEncoder to prevent cursor tampering.");
        rule.Category.Should().Be("Security");
        rule.DefaultSeverity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
        rule.IsEnabledByDefault.Should().BeTrue();
        rule.HelpLinkUri.Should().Be("https://github.com/ericksonlopezf/dotnet-pagination/blob/main/SECURITY.md#known-security-boundaries");
    }
}
