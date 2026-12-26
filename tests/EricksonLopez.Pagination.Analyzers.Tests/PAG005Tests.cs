// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public class PAG005Tests
{
    private static readonly Dictionary<string, string> PublishAotEnabled = new()
    {
        ["build_property.PublishAot"] = "true"
    };

    [Fact]
    public async Task ToCursorPagedListAsync_WithPublishAot_AndWithoutSourceGenerator_ReportsPAG005()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.Diagnostic("PAG005").WithSpan(11, 27, 11, 49);
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled, expected);
    }

    [Theory]
    [InlineData("build_property.PublishTrimmed", "true")]
    [InlineData("build_property.IsAotCompatible", "true")]
    [InlineData("build_property.EnableAotAnalyzer", "true")]
    public async Task ToCursorPagedListAsync_WithAotOrTrimmingProperty_WithoutSourceGenerator_ReportsPAG005(string propertyKey, string propertyValue)
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.Diagnostic("PAG005").WithSpan(11, 27, 11, 49);
        var options = new Dictionary<string, string> { [propertyKey] = propertyValue };
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, options, expected);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithoutAotProperties_OrFalse_DoesNotReportPAG005()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code);

        var disabledOptions = new Dictionary<string, string>
        {
            ["build_property.PublishAot"] = "false",
            ["build_property.PublishTrimmed"] = "false"
        };
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, disabledOptions);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithGeneratedRegistryFactory_DoesNotReportPAG005()
    {
        var code = @"
namespace EricksonLopez.Pagination.Generated
{
    public static class CursorDecoderRegistryFactory { }
}

namespace TestNamespace;

using System.Linq;
using EricksonLopez.Pagination;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithLegacySourceGeneratorMarker_DoesNotReportPAG005()
    {
        var code = @"
namespace EricksonLopez.Pagination.Generated
{
    public static class CursorDecoderServiceCollectionExtensions { }
}

namespace TestNamespace;

using System.Linq;
using EricksonLopez.Pagination;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled);
    }

    [Fact]
    public async Task ToCursorPagedList_WithPublishAot_WithoutSourceGenerator_ReportsPAG005()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.ToCursorPagedList(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.Diagnostic("PAG005").WithSpan(11, 27, 11, 44);
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled, expected);
    }

    [Fact]
    public async Task ThirdPartyToCursorPagedListAsync_WithPublishAot_DoesNotReportPAG005()
    {
        var code = @"
using System.Linq;

namespace ThirdParty
{
    public static class OtherExt
    {
        public static void ToCursorPagedListAsync<T>(this IQueryable<T> query) { }
    }
}

namespace TestNamespace;

using ThirdParty;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        query.ToCursorPagedListAsync();
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled);
    }

    [Fact]
    public async Task DirectInvocation_DoesNotReport()
    {
        var code = @"

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(System.Action act)
    {
        act();
    }
}";
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled);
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
        await AnalyzerTestVerifier<SourceGeneratorRecommendationAnalyzer>.VerifyAnalyzerAsync(code, PublishAotEnabled);
    }

    [Fact]
    public void DiagnosticDescriptor_HasExpectedProperties()
    {
        var analyzer = new SourceGeneratorRecommendationAnalyzer();
        var rule = analyzer.SupportedDiagnostics[0];

        rule.Id.Should().Be("PAG005");
        rule.Title.ToString().Should().Be("Consider using EricksonLopez.Pagination.SourceGenerators");
        rule.MessageFormat.ToString().Should().Be("Cursor pagination methods rely on reflection if the EricksonLopez.Pagination.SourceGenerators package is not installed. Install the package to enable AOT support and zero-allocation decoders.");
        rule.Description.ToString().Should().Be("Source generators generate optimized cursor decoders at compile time, eliminating runtime reflection and making the code compatible with NativeAOT.");
        rule.Category.Should().Be("Performance");
        rule.DefaultSeverity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Info);
        rule.IsEnabledByDefault.Should().BeTrue();
    }
}
