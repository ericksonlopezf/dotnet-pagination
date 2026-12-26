// Copyright © Erickson Lopez. MIT License.
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public class PAG008Tests
{
    [Fact]
    public async Task NewBase64CursorEncoder_ReportsPAG008()
    {
        var code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class Base64CursorEncoder : ICursorEncoder {}
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod()
    {
        var encoder = new EricksonLopez.Pagination.Base64CursorEncoder();
    }
}";
        var expected = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008")
            .WithSpan(15, 23, 15, 73)
            .WithArguments("Base64CursorEncoder");
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task GenericInvocation_WithBase64CursorEncoder_AndAbstractionsICursorEncoder_ReportsPAG008()
    {
        var code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class Base64CursorEncoder : ICursorEncoder {}
}

namespace Microsoft.Extensions.DependencyInjection
{
    public static class ServiceExtensions
    {
        public static void AddSingleton<TService, TImplementation>() {}
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod()
    {
        Microsoft.Extensions.DependencyInjection.ServiceExtensions.AddSingleton<EricksonLopez.Pagination.Abstractions.ICursorEncoder, EricksonLopez.Pagination.Base64CursorEncoder>();
    }
}";
        var expected = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008")
            .WithSpan(23, 9, 23, 182)
            .WithArguments("Base64CursorEncoder");
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task TypeOf_Base64CursorEncoder_ReportsPAG008()
    {
        var code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class Base64CursorEncoder : ICursorEncoder {}
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod()
    {
        var t = typeof(EricksonLopez.Pagination.Base64CursorEncoder);
    }
}";
        var expected = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008")
            .WithSpan(15, 17, 15, 69)
            .WithArguments("Base64CursorEncoder");
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task HmacDevelopmentDefault_ReportsPAG008()
    {
        var code = @"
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
    public ICursorEncoder GetEncoder() => EricksonLopez.Pagination.HmacCursorEncoder.DevelopmentDefault;
}";
        var expected = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008")
            .WithSpan(16, 43, 16, 104)
            .WithArguments("HmacCursorEncoder.DevelopmentDefault");
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task AdditionalBase64Usages_DefaultIsCastGenericObjectCreation_ReportPAG008()
    {
        var code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class Base64CursorEncoder : ICursorEncoder {}
}

namespace TestNamespace;

public class Wrapper<T> {}

public class TestClass
{
    public void TestMethod(object obj)
    {
        var d = default(EricksonLopez.Pagination.Base64CursorEncoder);
        var b = obj is EricksonLopez.Pagination.Base64CursorEncoder;
        var c = (EricksonLopez.Pagination.Base64CursorEncoder)obj;
        var w = new Wrapper<EricksonLopez.Pagination.Base64CursorEncoder>();
    }
}";
        var d1 = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008").WithSpan(17, 17, 17, 70).WithArguments("Base64CursorEncoder");
        var d2 = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008").WithSpan(18, 17, 18, 68).WithArguments("Base64CursorEncoder");
        var d3 = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008").WithSpan(19, 17, 19, 66).WithArguments("Base64CursorEncoder");
        var d4 = AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.Diagnostic("PAG008").WithSpan(20, 17, 20, 76).WithArguments("Base64CursorEncoder");
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code, d1, d2, d3, d4);
    }

    [Fact]
    public async Task NewHmacCursorEncoder_DoesNotReportPAG008()
    {
        var code = @"
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination
{
    public class HmacCursorEncoder : ICursorEncoder 
    {
        public HmacCursorEncoder(string key) {}
    }
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod()
    {
        var encoder = new EricksonLopez.Pagination.HmacCursorEncoder(""secret"");
    }
}";
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public async Task UnrelatedBase64Class_DoesNotReportPAG008()
    {
        var code = @"
namespace OtherCompany.Utils
{
    public class Base64CursorEncoder {}
}

namespace TestNamespace;

public class TestClass
{
    public void TestMethod()
    {
        var encoder = new OtherCompany.Utils.Base64CursorEncoder();
    }
}";
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public void DiagnosticDescriptor_HasExpectedProperties()
    {
        var analyzer = new ExplicitBase64CursorEncoderAnalyzer();
        var rule = analyzer.SupportedDiagnostics[0];

        rule.Id.Should().Be("PAG008");
        rule.Title.ToString().Should().Be("Explicit Use of Insecure Cursor Encoder");
        rule.MessageFormat.ToString().Should().Be("Explicit use of {0} is insecure and vulnerable to cursor tampering. Use HmacCursorEncoder with a secret key instead.");
        rule.Description.ToString().Should().Be("Base64 cursor encoding and DevelopmentDefault HMAC keys are vulnerable to tampering and manipulation. Configure HmacCursorEncoder with a secret key for tamper-resistant cursors.");
        rule.Category.Should().Be("Security");
        rule.DefaultSeverity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
        rule.IsEnabledByDefault.Should().BeTrue();
        rule.HelpLinkUri.Should().Be("https://github.com/ericksonlopezf/dotnet-pagination/blob/main/SECURITY.md#known-security-boundaries");
    }

    [Fact]
    public async Task TypeOf_NonEncoderAndArray_AndNonMatchingGenericInvocation_DoesNotReportPAG008()
    {
        var code = @"
namespace TestNamespace;

public class TestClass
{
    public static void GenericCall<T1, T2>() { }

    public void TestMethod()
    {
        var t1 = typeof(string);
        var t2 = typeof(int[]);
        GenericCall<string, int[]>();
    }
}";
        await AnalyzerTestVerifier<ExplicitBase64CursorEncoderAnalyzer>.VerifyAnalyzerAsync(code);
    }
}
