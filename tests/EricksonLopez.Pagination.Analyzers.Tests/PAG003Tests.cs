// Copyright © Erickson Lopez. MIT License.
using System.Threading.Tasks;
using Xunit;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public class PAG003Tests
{
    [Fact]
    public async Task IOrderedQueryable_BeforeToCursorPagedListAsync_ReportsPAG003()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IOrderedQueryable<string> query)
    {
        var paged = query.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG003").WithSpan(11, 27, 11, 49);
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task IOrderedQueryable_BeforeSyncToCursorPagedList_ReportsPAG003()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IOrderedQueryable<string> query)
    {
        var paged = query.ToCursorPagedList(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG003").WithSpan(11, 27, 11, 44);
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task OrderByAssignedToLocal_BeforeToCursorPagedListAsync_ReportsPAG003()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        IQueryable<string> ordered = query.OrderBy(x => x);
        var paged = ordered.ToCursorPagedListAsync(new CursorPaginationParameters());
    }
}";
        var expected = AnalyzerTestVerifier<MissingOrderByAnalyzer>.Diagnostic("PAG003").WithSpan(12, 29, 12, 51);
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(code, expected);
    }

    [Fact]
    public async Task KeysetBuilder_ToCursorPagedListAsync_DoesNotReportPAG003()
    {
        var code = @"
using System.Linq;
using EricksonLopez.Pagination;

namespace TestNamespace;

public class TestClass
{
    public void TestMethod(IQueryable<string> query)
    {
        var paged = query.Keyset(new CursorPaginationParameters())
            .Ascending(x => x)
            .ToCursorPagedListAsync();
    }
}";
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(code);
    }

    [Fact]
    public async Task IQueryable_BeforeToCursorPagedListAsync_DoesNotReport()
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
        await AnalyzerTestVerifier<MissingOrderByAnalyzer>.VerifyAnalyzerAsync(code);
    }
}
