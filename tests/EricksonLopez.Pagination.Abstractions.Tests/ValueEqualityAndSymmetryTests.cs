// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace EricksonLopez.Pagination.Abstractions.Tests;

public class ValueEqualityAndSymmetryTests
{
    [Fact]
    public void PaginationParameters_DefaultStruct_EqualsStaticDefault()
    {
        var def = default(PaginationParameters);
        var explicitDefault = PaginationParameters.Default;
        var createdDefault = PaginationParameters.Create(1, 10);

        def.Equals(explicitDefault).Should().BeTrue();
        (def == explicitDefault).Should().BeTrue();
        (def != explicitDefault).Should().BeFalse();
        def.Equals((object)explicitDefault).Should().BeTrue();
        def.GetHashCode().Should().Be(explicitDefault.GetHashCode());

        def.Equals(createdDefault).Should().BeTrue();
        def.GetHashCode().Should().Be(createdDefault.GetHashCode());
    }

    [Fact]
    public void CursorPaginationParameters_DefaultStruct_EqualsNewParameterless()
    {
        var def = default(CursorPaginationParameters);
        var emptyNew = new CursorPaginationParameters();
        var createdEmpty = CursorPaginationParameters.Create();

        def.Equals(emptyNew).Should().BeTrue();
        (def == emptyNew).Should().BeTrue();
        def.GetHashCode().Should().Be(emptyNew.GetHashCode());
        def.Equals(createdEmpty).Should().BeTrue();

        def.Equals(CursorPaginationParameters.Default).Should().BeFalse();
    }

    [Fact]
    public void FilterAndSortParameters_DefaultStruct_EqualsEmpty()
    {
        default(FilterParameters).Equals(FilterParameters.Empty).Should().BeTrue();
        (default(FilterParameters) == FilterParameters.Empty).Should().BeTrue();
        default(FilterParameters).GetHashCode().Should().Be(FilterParameters.Empty.GetHashCode());

        default(SortParameters).Equals(SortParameters.Empty).Should().BeTrue();
        (default(SortParameters) == SortParameters.Empty).Should().BeTrue();
        default(SortParameters).GetHashCode().Should().Be(SortParameters.Empty.GetHashCode());
    }

    [Property]
    public void PaginationParameters_ValueEquality_MatchesObservableProperties(PositiveInt pageSeed, PositiveInt sizeSeed)
    {
        int page = (pageSeed.Get % 1000) + 1;
        int pageSize = (sizeSeed.Get % 100_000) + 1;

        var a = PaginationParameters.Create(page, pageSize);
        var b = new PaginationParameters { Page = page, PageSize = pageSize };

        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void PaginationParameters_GetOffset_And_GetCheckedSkip_PreventInt32Overflow()
    {
        int pageSize = 100;
        int maxValidPage = (int.MaxValue / pageSize) + 1;
        var atBoundary = PaginationParameters.Create(maxValidPage, pageSize);
        atBoundary.GetOffset().Should().Be((long)(maxValidPage - 1) * pageSize);
        atBoundary.GetCheckedSkip().Should().Be((maxValidPage - 1) * pageSize);

        int overflowPage = maxValidPage + 1;
        var overBoundary = PaginationParameters.Create(overflowPage, pageSize);
        overBoundary.GetOffset().Should().BeGreaterThan(int.MaxValue);

        Action act = () => overBoundary.GetCheckedSkip();
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("Page")
            .WithMessage("*exceeds Int32.MaxValue*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("&&&")]
    [InlineData("=10")]
    [InlineData("unknown=10")]
    public void PaginationParameters_And_CursorPaginationParameters_TryParse_SymmetricRejection(string? input)
    {
        PaginationParameters.TryParse(input, null, out var p).Should().BeFalse();
        p.Should().Be(default(PaginationParameters));

        CursorPaginationParameters.TryParse(input, null, out var cp).Should().BeFalse();
        cp.Should().Be(default(CursorPaginationParameters));
    }

    [Fact]
    public void PaginationParameters_TryParse_TooLongInput_ReturnsFalse()
    {
        var oversized = "page=1&" + new string('x', 4100);
        PaginationParameters.TryParse(oversized, null, out _).Should().BeFalse();
    }

    [Fact]
    public void CursorPaginationParameters_TryParse_TooLongInputOrCursor_ReturnsFalse()
    {
        var oversizedTotal = "first=10&after=" + new string('a', 16385);
        CursorPaginationParameters.TryParse(oversizedTotal, null, out _).Should().BeFalse();

        var oversizedCursor = "first=10&after=" + new string('a', 8193);
        CursorPaginationParameters.TryParse(oversizedCursor, null, out _).Should().BeFalse();
    }

    [Fact]
    public void SortParameters_TryParse_TooLongInput_ReturnsFalse()
    {
        var atMax = new string('a', 5000);
        SortParameters.TryParse(atMax, null, out var parsed).Should().BeTrue();
        parsed.Value.Should().Be(atMax);

        var oversized = new string('a', 5001);
        SortParameters.TryParse(oversized, null, out _).Should().BeFalse();
    }

    [Fact]
    public void KillerTests_MutualExclusionOrder_HashCodes_And_ParserBoundaries()
    {
        // Reverse order AND forward order mutual exclusion messages
        Action f1 = () => _ = new CursorPaginationParameters { First = 10, Last = 5 };
        f1.Should().Throw<ArgumentException>().WithMessage("*First and Last*");
        Action a1 = () => _ = new CursorPaginationParameters { Last = 5, First = 10 };
        Action a2 = () => _ = new CursorPaginationParameters { Before = "b", First = 10 };
        Action a3 = () => _ = new CursorPaginationParameters { Last = 5, After = "a" };
        Action a4 = () => _ = new CursorPaginationParameters { Before = "b", After = "a" };
        a1.Should().Throw<ArgumentException>().WithMessage("*First and Last*");
        a2.Should().Throw<ArgumentException>().WithMessage("*First and Before*");
        a3.Should().Throw<ArgumentException>().WithMessage("*After and Last*");
        a4.Should().Throw<ArgumentException>().WithMessage("*After and Before*");

        Action a5 = () => _ = new CursorPaginationParameters { After = "a", Before = "b" };
        a5.Should().Throw<ArgumentException>().WithMessage("*Before and After*");
        Action a6 = () => _ = new CursorPaginationParameters { First = 10, Before = "b" };
        a6.Should().Throw<ArgumentException>().WithMessage("*Before and First*");
        Action a7 = () => _ = new CursorPaginationParameters { After = "a", Last = 5 };
        a7.Should().Throw<ArgumentException>().WithMessage("*Last and After*");

        // Distinct GetHashCode across all CursorPaginationParameters / FilterParameters / SortParameters fields (single-field deltas)
        var c1 = CursorPaginationParameters.Create(first: 10, after: "a");
        var c2 = CursorPaginationParameters.Create(first: 11, after: "a");
        var c3 = CursorPaginationParameters.Create(first: 10, after: "b");
        var c4 = CursorPaginationParameters.Create(last: 10, before: "a");
        var c5 = CursorPaginationParameters.Create(last: 11, before: "a");
        var c6 = CursorPaginationParameters.Create(last: 10, before: "b");
        c1.GetHashCode().Should().NotBe(c2.GetHashCode());
        c1.GetHashCode().Should().NotBe(c3.GetHashCode());
        c4.GetHashCode().Should().NotBe(c5.GetHashCode());
        c4.GetHashCode().Should().NotBe(c6.GetHashCode());
        c1.GetHashCode().Should().NotBe(c4.GetHashCode());

        FilterParameters.From("a=1").GetHashCode().Should().NotBe(FilterParameters.From("b=2").GetHashCode());
        SortParameters.From("a asc").GetHashCode().Should().NotBe(SortParameters.From("b desc").GetHashCode());

        // Parser boundary and mutant killers
        PaginationParameters.TryParse("&page=2", null, out var pp1).Should().BeTrue();
        pp1.Page.Should().Be(2);
        PaginationParameters.TryParse("page=1&pageSize=100001", null, out _).Should().BeFalse();
        PaginationParameters.TryParse("page=1&pageSize=0", null, out _).Should().BeFalse();
        PaginationParameters.TryParse("=10&page=2", null, out _).Should().BeFalse();
        PaginationParameters.TryParse("page=&pageSize=20", null, out var pp2).Should().BeTrue();
        pp2.PageSize.Should().Be(20);
        PaginationParameters.TryParse("page=2&pageSize=", null, out var pp3).Should().BeTrue();
        pp3.Page.Should().Be(2);
        var exact4096 = "page=1&" + new string('x', 4096 - 7);
        exact4096.Length.Should().Be(4096);
        PaginationParameters.TryParse(exact4096, null, out _).Should().BeTrue();

        CursorPaginationParameters.TryParse("&first=10", null, out var cp1).Should().BeTrue();
        cp1.First.Should().Be(10);
        CursorPaginationParameters.TryParse("=10&first=10", null, out _).Should().BeFalse();
        CursorPaginationParameters.TryParse("first=100000", null, out var cpMaxF).Should().BeTrue();
        cpMaxF.First.Should().Be(100_000);
        CursorPaginationParameters.TryParse("last=100000", null, out var cpMaxL).Should().BeTrue();
        cpMaxL.Last.Should().Be(100_000);
        CursorPaginationParameters.TryParse("after=&first=5", null, out var cpAfterEmpty).Should().BeTrue();
        cpAfterEmpty.After.Should().BeNull();
        CursorPaginationParameters.TryParse("before=&last=5", null, out var cpBeforeEmpty).Should().BeTrue();
        cpBeforeEmpty.Before.Should().BeNull();

        var exactCursor8192 = new string('a', 8192);
        CursorPaginationParameters.TryParse("after=" + exactCursor8192, null, out var cpAfterMax).Should().BeTrue();
        cpAfterMax.After.Should().Be(exactCursor8192);
        CursorPaginationParameters.TryParse("before=" + exactCursor8192, null, out var cpBeforeMax).Should().BeTrue();
        cpBeforeMax.Before.Should().Be(exactCursor8192);
        CursorPaginationParameters.TryParse("before=" + new string('a', 8193), null, out _).Should().BeFalse();
        CursorPaginationParameters.TryParse("last=5&before=" + new string('a', 8193), null, out _).Should().BeFalse();
        CursorPaginationParameters.TryParse("first=5&after=" + new string('a', 8193), null, out _).Should().BeFalse();

        var exactTotal16384 = "first=10&after=" + new string('a', 8192) + "&extra=" + new string('b', 16384 - 15 - 8192 - 7);
        exactTotal16384.Length.Should().Be(16_384);
        CursorPaginationParameters.TryParse(exactTotal16384, null, out _).Should().BeTrue();

        // FilterParameters comma/pipe mutant killers
        FilterParameters.TryParse(",a=1", null, out _).Should().BeTrue();
        FilterParameters.TryParse("|a=1", null, out _).Should().BeTrue();
        FilterParameters.TryParse(",a=1,invalid", null, out _).Should().BeFalse();
        FilterParameters.TryParse("|a=1|invalid", null, out _).Should().BeFalse();
        FilterParameters.TryParse("," + string.Join(",", System.Linq.Enumerable.Repeat("a=1", 50)), null, out _).Should().BeTrue();
        FilterParameters.TryParse("a=1,invalid", null, out _).Should().BeFalse();
        FilterParameters.TryParse("a=1|invalid", null, out _).Should().BeFalse();
        FilterParameters.TryParse("invalid|b=1", null, out _).Should().BeFalse();
        FilterParameters.TryParse("a=1|b=2", null, out _).Should().BeTrue();

        Action getZeroDefault = () => new CursorPaginationParameters().GetPageSize(0);
        getZeroDefault.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("defaultSize");
    }
}
