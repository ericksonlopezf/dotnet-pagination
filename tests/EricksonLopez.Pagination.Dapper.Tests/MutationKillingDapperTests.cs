// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public sealed class MutationKillingDapperTests
{
    private sealed class ItemRow
    {
        public int Id { get; set; }
        public int Bucket { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
    }

    private sealed class WindowRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public long TotalCount { get; set; }
    }

    private sealed class CapturingFactory : ICursorPagedListFactory, IPagedListFactory
    {
        public bool CursorFactoryUsed { get; private set; }
        public bool PagedFactoryUsed { get; private set; }

        public ICursorPagedList<T> CreateCursorPagedList<T>(
            IReadOnlyList<T> items, long? totalCount, string? startCursor, string? endCursor, bool hasPreviousPage, bool hasNextPage)
        {
            CursorFactoryUsed = true;
            return new CursorPagedList<T>(items, startCursor, endCursor, hasPreviousPage, hasNextPage);
        }

        public IPagedList<T> CreatePagedList<T>(
            IReadOnlyList<T> items, long? totalCount, int page, int pageSize, bool? hasNextPage)
        {
            PagedFactoryUsed = true;
            return totalCount.HasValue
                ? PagedList<T>.WithCount(items, new PaginationParameters { Page = page, PageSize = pageSize }, totalCount.Value)
                : PagedList<T>.WithoutCount(items, new PaginationParameters { Page = page, PageSize = pageSize }, hasNextPage ?? false);
        }
    }

    private sealed class NullEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => null;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
    }

    // SqlStatementAnalyzer Boundary & Lexical Edge Cases

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n")]
    public void SqlStatementAnalyzer_NullOrWhitespaceSql_ThrowsArgumentException(string? badSql)
    {
        Action a1 = () => SqlStatementAnalyzer.HasTopLevelWhereClause(badSql!);
        Action a2 = () => SqlStatementAnalyzer.AnalyzeTopLevelQuery(badSql!, out _, out _);
        Action a3 = () => SqlStatementAnalyzer.AppendCursorFilter(badSql!, "Id > 0");
        a1.Should().Throw<ArgumentException>();
        a2.Should().Throw<ArgumentException>();
        a3.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SqlStatementAnalyzer_AppendCursorFilter_NullOrWhitespacePredicate_ThrowsArgumentException(string? badPredicate)
    {
        Action act = () => SqlStatementAnalyzer.AppendCursorFilter("SELECT * FROM Orders", badPredicate!);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("SELECT 'C:\\' WHERE 1=1 FROM T", true)]
    [InlineData("SELECT 'it''s WHERE' FROM T", false)]
    [InlineData("SELECT \"col\\\"WHERE\", \"col\"\"WHERE\" FROM T WHERE Id = 1", true)]
    [InlineData("SELECT \"col\\\" WHERE x = 1 FROM T", true)]
    [InlineData("SELECT `col``WHERE`, `other` FROM T", false)]
    [InlineData("SELECT [col]]WHERE], [other] FROM T", false)]
    [InlineData("SELECT [unclosed WHERE", false)]
    [InlineData("SELECT 'unclosed backslash \\", false)]
    [InlineData("SELECT * FROM T -- WHERE 1=1", false)]
    [InlineData("SELECT * FROM T -- comment\nWHERE Id = 1", true)]
    [InlineData("SELECT * FROM T /* * WHERE 1=1 */", false)]
    [InlineData("SELECT * FROM T /* unclosed WHERE 1=1", false)]
    [InlineData("SELECT * FROM T ) WHERE Id = 1", true)]
    [InlineData("SELECT * FROM (SELECT * FROM (SELECT 1) WHERE Id = 1) x", false)]
    [InlineData("SELECT 1$", false)]
    [InlineData("SELECT $1, $2 WHERE Id = $1", true)]
    [InlineData("SELECT $tag_1$WHERE UNION GROUP BY HAVING$tag_1$ FROM T", false)]
    [InlineData("SELECT $not_closed WHERE Id = 1", true)]
    [InlineData("SELECT $$unterminated WHERE Id = 1", false)]
    [InlineData("SELECT _where, t.where, @where, :where, $where FROM T", false)]
    public void SqlStatementAnalyzer_LexicalBoundaries_BehaveAccurately(string sql, bool expectedHasWhere)
    {
        SqlStatementAnalyzer.HasTopLevelWhereClause(sql).Should().Be(expectedHasWhere);
    }

    [Fact]
    public void SqlStatementAnalyzer_GroupByAndHavingEdgeCases_DetectExactTailIndex()
    {
        // GROUP at EOF / non-BY word / GROUP BY_X must not be treated as GROUP BY clause
        SqlStatementAnalyzer.AppendCursorFilter("SELECT GROUP_ID FROM T", "Id > 0")
            .Should().Be("SELECT GROUP_ID FROM T WHERE Id > 0");
        SqlStatementAnalyzer.AppendCursorFilter("SELECT 1 FROM T GROUP", "Id > 0")
            .Should().Be("SELECT 1 FROM T GROUP WHERE Id > 0");
        SqlStatementAnalyzer.AppendCursorFilter("SELECT 1 FROM T GROUP BY_CUSTOM", "Id > 0")
            .Should().Be("SELECT 1 FROM T GROUP BY_CUSTOM WHERE Id > 0");

        // HAVING after GROUP BY keeps tail index at GROUP BY
        var groupThenHaving = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Category, COUNT(*) FROM T   GROUP BY Category HAVING COUNT(*) > 1",
            "Id > 0");
        groupThenHaving.Should().Be("SELECT Category, COUNT(*) FROM T WHERE Id > 0 GROUP BY Category HAVING COUNT(*) > 1");

        // UNION after GROUP BY resets both hasWhere and tailClauseIndex
        var unionReset = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Category FROM A WHERE X = 1 GROUP BY Category UNION SELECT Category FROM B",
            "Category > @C");
        unionReset.Should().Be("SELECT Category FROM A WHERE X = 1 GROUP BY Category UNION SELECT Category FROM B WHERE Category > @C");

        // INTERSECT / EXCEPT also reset tailClauseIndex
        var exceptReset = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Category FROM A GROUP BY Category EXCEPT SELECT Category FROM B HAVING COUNT(*) > 0",
            "Category > @C");
        exceptReset.Should().Be(
            "SELECT Category FROM A GROUP BY Category EXCEPT SELECT Category FROM B WHERE Category > @C HAVING COUNT(*) > 0");
    }

    // CursorSqlBuilder Edge Cases & Mutant Killers

    [Fact]
    public void CursorSqlBuilder_Boundaries_NullGuards_AndCustomParametersPreservation()
    {
        var b = new CursorSqlBuilder();
        Action selectNull = () => b.Select(null!);
        Action whereNull = () => b.Where(null!);
        selectNull.Should().Throw<ArgumentNullException>();
        whereNull.Should().Throw<ArgumentNullException>();

        // Exact Select length boundary: 2000 ok, 2001 throws
        var maxSelect = string.Join(",", Enumerable.Range(1, 200).Select(i => $"Col{i:D6}")).Substring(0, 1999);
        new CursorSqlBuilder().Select(maxSelect).Should().NotBeNull();
        Action tooLongSelect = () => new CursorSqlBuilder().Select(new string('A', 2001));
        tooLongSelect.Should().Throw<ArgumentException>();

        // Exact Where length boundary: 4000 ok, 4001 throws
        var okWhere = "Id = " + new string('1', 3995);
        okWhere.Length.Should().Be(4000);
        new CursorSqlBuilder().Where(okWhere).Should().NotBeNull();
        Action tooLongWhere = () => new CursorSqlBuilder().Where("Id = " + new string('1', 3996));
        tooLongWhere.Should().Throw<ArgumentException>();

        // Valid math/word-boundary tokens in Where (operators -, /, *, word UNIONX, positional $1, escaped quotes '')
        var mathSql = new CursorSqlBuilder()
            .From("Orders")
            .Where("((Total - Discount) * 2 / 3 > 10) AND UNIONX = 'O''Reilly' AND Status = $1")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 5 });
        mathSql.Should().Contain("UNIONX = 'O''Reilly'");

        // Single trailing hyphen/slash/star at end of condition should fail/handle cleanly; '--', '/*', '*/' fail
        Action badSlashStar = () => new CursorSqlBuilder().Where("1=1 */");
        Action badUnterminatedComment = () => new CursorSqlBuilder().Where("1=1 /* open");
        Action badTrailingQuote = () => new CursorSqlBuilder().Where("Name = 'open''");
        badSlashStar.Should().Throw<ArgumentException>();
        badUnterminatedComment.Should().Throw<ArgumentException>();
        badTrailingQuote.Should().Throw<ArgumentException>();

        // UseDialect resets default prefix unless WithParameters was explicitly called
        var switched = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.Oracle)
            .UseDialect(DatabaseDialect.PostgreSql)
            .From("Orders")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 5, After = "c" });
        switched.Should().Contain("Id > @Cursor").And.EndWith("LIMIT @__Pagination_Limit__");

        var preserved = new CursorSqlBuilder()
            .WithParameters(":CustomCur", ":CustomLim")
            .UseDialect(DatabaseDialect.SqlServer)
            .From("Orders")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 5, After = "c" });
        preserved.Should().Contain("Id > :CustomCur").And.EndWith("FETCH NEXT :CustomLim ROWS ONLY");

        // Mixed 3-column ASC/DESC/ASC forward & backward + same-direction DESC on MySql
        var mixed3Back = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .From("Orders")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Tag", SortDirection.Descending)
            .ThenBy("Id", SortDirection.Ascending)
            .Build(new CursorPaginationParameters { Before = "c" });
        mixed3Back.Should().Contain("ORDER BY Bucket DESC, Tag ASC, Id DESC");

        var mysqlDesc = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.MySql)
            .From("Orders")
            .OrderBy("Bucket", SortDirection.Descending)
            .ThenBy("Id", SortDirection.Descending)
            .Build(new CursorPaginationParameters { First = 5, After = "c" });
        mysqlDesc.Should().Contain("(Bucket, Id) < (@Cursor0, @Cursor1)");
    }

    // DapperKeysetBuilder Full Branch Coverage

    [Fact]
    public async Task DapperKeysetBuilder_ConfigurationGuards_TenantEdgeCases_AndTransactionFlow()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Items (Id INTEGER PRIMARY KEY, Bucket INTEGER NOT NULL, Code TEXT NOT NULL, Tag TEXT NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Items (Id, Bucket, Code, Tag) VALUES (1, 1, 'A%1', 'T|1'), (2, 1, 'B|2', 'T%2'), (3, 2, 'C', 'T3');");

        // Parameter validation boundary mutants (0 vs 1)
        var baseB = new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters());
        Action zeroDefault = () => baseB.WithDefaultPageSize(0);
        Action zeroMax = () => baseB.WithMaxPageSize(0);
        Action emptyCols = () => baseB.WithCursorColumns();
        Action emptyDecs = () => baseB.WithCursorDecoder();
        Action badTenant = () => baseB.WithTenant("   ");
        Action nullEncoder = () => baseB.WithEncoder(null!);
        Action nullFactory = () => baseB.WithFactory(null!);
        zeroDefault.Should().Throw<ArgumentOutOfRangeException>();
        zeroMax.Should().Throw<ArgumentOutOfRangeException>();
        emptyCols.Should().Throw<ArgumentException>();
        emptyDecs.Should().Throw<ArgumentException>();
        badTenant.Should().Throw<ArgumentException>();
        nullEncoder.Should().Throw<ArgumentNullException>();
        nullFactory.Should().Throw<ArgumentNullException>();

        // Exact boundary 1 succeeds for WithDefaultPageSize(1) and WithMaxPageSize(1)
        var factory = new CapturingFactory();
        await using var tx = await conn.BeginTransactionAsync();
        var single = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 5 })
            .UseDialect(DatabaseDialect.Sqlite)
            .Select("Id, Bucket, Code, Tag")
            .From("Items")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Code", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Code, x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => p[1], p => int.Parse(p[2]))
            .WithTransaction(tx)
            .WithCommandTimeout(30)
            .WithCommandType(CommandType.Text)
            .WithDefaultPageSize(1)
            .WithMaxPageSize(1)
            .WithFactory(factory)
            .WithTenant("t-alpha")
            .ExecuteAsync();
        await tx.CommitAsync();

        factory.CursorFactoryUsed.Should().BeTrue();
        single.Should().ContainSingle(x => x.Id == 1);
        single.HasNextPage.Should().BeTrue();

        // 3-column WithTenant cursor round-trip (verifies escaping of % and | in multi-col tenant payload)
        var page2 = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 2, After = single.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Code", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Code, x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => p[1], p => int.Parse(p[2]))
            .WithTenant("t-alpha")
            .ExecuteAsync();
        page2.Select(x => x.Id).Should().Equal(2, 3);

        // Tenant cursor rejected when column count differs (even with same tenantId)
        Func<Task> diffColCount = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 2, After = single.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithTenant("t-alpha")
            .ExecuteAsync();
        await diffColCount.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Tenant cursor rejected without WithTenant()
        Func<Task> noTenant = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 2, After = single.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Code", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Code, x => x.Id.ToString())
            .ExecuteAsync();
        await noTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        // NullReturningEncoder throws InvalidPaginationCursorException when WithTenant active
        Func<Task> nullDecodedWithTenant = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1, After = "any" })
            .From("Items").OrderBy("Id").WithCursorColumns(x => x.Id.ToString())
            .WithEncoder(new NullEncoder()).WithTenant("t-alpha").ExecuteAsync();
        await nullDecodedWithTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        // WithAutoReverse(false) + Before-only backward keeps descending order & empty page returns null cursors
        var rawBack = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { Before = page2.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Code", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Code, x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => p[1], p => int.Parse(p[2]))
            .WithAutoReverse(false)
            .WithDefaultPageSize(2)
            .WithTenant("t-alpha")
            .ExecuteAsync();
        rawBack.Select(x => x.Id).Should().Equal(2, 1);
        rawBack.HasNextPage.Should().BeTrue();
        rawBack.HasPreviousPage.Should().BeFalse();

        var empty = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 5 })
            .From("Items").Where("Id > 999").OrderBy("Id").WithCursorColumns(x => x.Id.ToString()).ExecuteAsync();
        empty.Should().BeEmpty();
        empty.StartCursor.Should().BeNull();
        empty.EndCursor.Should().BeNull();
    }

    // DbConnectionPaginationExtensions & CursorExtensions Edge Cases

    [Fact]
    public async Task DbConnectionPaginationExtensions_WindowCount_And_StreamingGuards_KillMutants()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Items (Id INTEGER PRIMARY KEY, Bucket INTEGER NOT NULL, Code TEXT NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Items (Id, Bucket, Code) VALUES (1, 1, 'A'), (2, 1, 'B'), (3, 2, 'C');");

        var factory = new CapturingFactory();
        var windowSql = "SELECT Id, Code, COUNT(*) OVER() AS TotalCount FROM Items ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__";

        // Argument validation on ToPagedListWithWindowCountAsync
        Func<Task> nullConn = () => ((IDbConnection)null!).ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(windowSql, new PaginationParameters(), r => new ItemRow(), r => r.TotalCount);
        Func<Task> emptySql = () => conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>("  ", new PaginationParameters(), r => new ItemRow(), r => r.TotalCount);
        Func<Task> nullSel = () => conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(windowSql, new PaginationParameters(), null!, r => r.TotalCount);
        Func<Task> nullWin = () => conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(windowSql, new PaginationParameters(), r => new ItemRow(), null!);
        Func<Task> reservedKey = () => conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSql, new PaginationParameters(), r => new ItemRow(), r => r.TotalCount,
            param: new { __Pagination_Limit__ = 5 });
        await nullConn.Should().ThrowAsync<ArgumentNullException>();
        await emptySql.Should().ThrowAsync<ArgumentException>();
        await nullSel.Should().ThrowAsync<ArgumentNullException>();
        await nullWin.Should().ThrowAsync<ArgumentNullException>();
        await reservedKey.Should().ThrowAsync<InvalidOperationException>();

        // maxPageSize clamping + custom factory + transaction + whitespace fallbackCountSql
        await using var tx = await conn.BeginTransactionAsync();
        var clamped = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSql,
            new PaginationParameters { Page = 1, PageSize = 10 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            fallbackCountSql: "   ",
            transaction: tx,
            commandTimeout: 30,
            commandType: CommandType.Text,
            maxPageSize: 2,
            factory: factory);
        await tx.CommitAsync();
        factory.PagedFactoryUsed.Should().BeTrue();
        clamped.Should().HaveCount(2);
        clamped.TotalCount.Should().Be(3);

        // maxPageSize: null works without clamping + ToPagedAsyncEnumerable works with maxPageSize: null
        var unclamped = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSql,
            new PaginationParameters { Page = 2, PageSize = 10 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            fallbackCountSql: "   ",
            maxPageSize: null);
        unclamped.Should().BeEmpty();
        unclamped.TotalCount.Should().BeNull();

        var streamedOffset = new List<ItemRow>();
        await foreach (var row in conn.ToPagedAsyncEnumerable<ItemRow>(
            "SELECT Id, Bucket, Code FROM Items ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters { Page = 1, PageSize = 2 },
            maxPageSize: null))
        {
            streamedOffset.Add(row);
        }
        streamedOffset.Should().HaveCount(2);

        // ToCursorPagedListAsync composite autoReverse: false, Before-only, maxPageSize clamping & Before-only streaming error
        var enc = HmacCursorEncoder.DevelopmentDefault;
        var compBackward = await conn.ToCursorPagedListAsync<ItemRow, int, int>(
            "SELECT Id, Bucket, Code FROM Items WHERE (@Cursor1 IS NULL OR Bucket < @Cursor1 OR (Bucket = @Cursor1 AND Id < @Cursor2)) ORDER BY Bucket DESC, Id DESC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { Before = enc.Encode("2|3") },
            x => (x.Bucket, x.Id),
            defaultPageSize: 5,
            maxPageSize: 1,
            autoReverse: false);
        compBackward.Should().ContainSingle(x => x.Id == 2);
        compBackward.HasPreviousPage.Should().BeTrue();
        compBackward.HasNextPage.Should().BeTrue();

        Func<Task> beforeStream = async () =>
        {
            await foreach (var _ in conn.ToCursorPagedAsyncEnumerable<ItemRow, int>(
                "SELECT Id, Bucket, Code FROM Items ORDER BY Id LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters { Before = enc.Encode("2") },
                x => x.Id))
            {
            }
        };
        await beforeStream.Should().ThrowAsync<InvalidOperationException>();

        // 2-key ToStreamingAsyncEnumerable chunkSize <= 0 & duplicate-key loop guard
        Func<Task> zero2Key = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<ItemRow, int, int>(
                "SELECT Id, Bucket, Code FROM Items ORDER BY Bucket, Id LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Bucket, x => x.Id, chunkSize: 0))
            {
            }
        };
        await zero2Key.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> stalled2Key = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<ItemRow, int, int>(
                "SELECT Id, Bucket, Code FROM Items WHERE (@Cursor1 IS NULL OR Bucket >= @Cursor1) ORDER BY Bucket, Id LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Bucket, x => x.Id, chunkSize: 1))
            {
            }
        };
        await stalled2Key.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void CursorSqlBuilder_RejectsBackslashEscapesInsideSingleQuotedLiterals()
    {
        var builder = new CursorSqlBuilder().Select("Id, Name").From("Users");

        Action mysqlBreakout = () => builder.Where("Name = 'a\\'' ; DROP TABLE Users; -- '");
        Action trailingBackslash = () => builder.Where("Name = 'foo\\'");

        mysqlBreakout.Should().Throw<ArgumentException>()
            .WithMessage("*Backslash escapes*");
        trailingBackslash.Should().Throw<ArgumentException>()
            .WithMessage("*Backslash escapes*");

        var valid = new CursorSqlBuilder()
            .Select("Id, Name")
            .From("Users")
            .Where("Name = 'O''Brien'")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 10 });
        valid.Should().Contain("Name = 'O''Brien'");
    }

    private sealed class TypedCursorRow
    {
        public int Id { get; set; }
        public string K1Text { get; set; } = string.Empty;
        public string K2Text { get; set; } = string.Empty;

        public Guid K1Guid => Guid.Parse(K1Text);
        public DateTimeOffset K2Dto => DateTimeOffset.Parse(K2Text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public DateTime K1Dt => DateTime.Parse(K1Text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public DateOnly K2DateOnly => DateOnly.Parse(K2Text, System.Globalization.CultureInfo.InvariantCulture);
        public TimeOnly K1TimeOnly => TimeOnly.Parse(K1Text, System.Globalization.CultureInfo.InvariantCulture);
        public TimeSpan K2TimeSpan => TimeSpan.Parse(K2Text, System.Globalization.CultureInfo.InvariantCulture);
        public DayOfWeek K1Enum => Enum.Parse<DayOfWeek>(K1Text, ignoreCase: true);
    }

    [Fact]
    public async Task CompositeCursor_DecodesTypedKeys_Guid_DateTimeOffset_DateTime_DateOnly_TimeOnly_TimeSpan_Enum()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE TypedItems (Id INTEGER PRIMARY KEY, K1Text TEXT NOT NULL, K2Text TEXT NOT NULL);");

        var g1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var g2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var dto1 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var dto2 = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);

        await conn.ExecuteAsync(
            "INSERT INTO TypedItems (Id, K1Text, K2Text) VALUES (@Id, @K1Text, @K2Text);",
            new[]
            {
                new { Id = 1, K1Text = g1.ToString(), K2Text = dto1.ToString("O") },
                new { Id = 2, K1Text = g2.ToString(), K2Text = dto2.ToString("O") },
            });

        var enc = HmacCursorEncoder.DevelopmentDefault;

        // 1. (Guid, DateTimeOffset)
        var guidDtoCursor = enc.Encode($"{g1}|{dto1:O}");
        var pGuidDto = await conn.ToCursorPagedListAsync<TypedCursorRow, Guid, DateTimeOffset>(
            "SELECT Id, K1Text, K2Text FROM TypedItems WHERE (@Cursor1 IS NULL OR (K1Text > @Cursor1 OR (K1Text = @Cursor1 AND K2Text > @Cursor2))) ORDER BY K1Text ASC, K2Text ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = guidDtoCursor },
            r => (r.K1Guid, r.K2Dto));
        pGuidDto.Should().ContainSingle(r => r.Id == 2);

        // 2. (DateTime, DateOnly)
        await conn.ExecuteAsync("DELETE FROM TypedItems;");
        await conn.ExecuteAsync(
            "INSERT INTO TypedItems (Id, K1Text, K2Text) VALUES (1, '2026-01-01T10:00:00.0000000Z', '2026-01-01'), (2, '2026-01-02T10:00:00.0000000Z', '2026-01-02');");
        var dtCursor = enc.Encode("2026-01-01T10:00:00.0000000Z|2026-01-01");
        var pDtDateOnly = await conn.ToCursorPagedListAsync<TypedCursorRow, DateTime, DateOnly>(
            "SELECT Id, K1Text, K2Text FROM TypedItems WHERE (@Cursor1 IS NULL OR K1Text > @Cursor1) ORDER BY Id ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = dtCursor },
            r => (r.K1Dt, r.K2DateOnly),
            cursorDecoder: null);
        pDtDateOnly.Should().ContainSingle(r => r.Id == 2);

        // Replace table data for clean TimeOnly/TimeSpan & Enum roundtrips
        await conn.ExecuteAsync("DELETE FROM TypedItems;");
        await conn.ExecuteAsync(
            "INSERT INTO TypedItems (Id, K1Text, K2Text) VALUES (1, '08:30:00', '00:05:00'), (2, '09:30:00', '00:10:00');");
        var timeCursor = enc.Encode("08:30:00|00:05:00");
        var pTime = await conn.ToCursorPagedListAsync<TypedCursorRow, TimeOnly, TimeSpan>(
            "SELECT Id, K1Text, K2Text FROM TypedItems WHERE (@Cursor1 IS NULL OR K1Text > @Cursor1) ORDER BY Id ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = timeCursor },
            r => (r.K1TimeOnly, r.K2TimeSpan));
        pTime.Should().ContainSingle(r => r.Id == 2);

        await conn.ExecuteAsync("DELETE FROM TypedItems;");
        await conn.ExecuteAsync(
            "INSERT INTO TypedItems (Id, K1Text, K2Text) VALUES (1, 'Monday', 'alpha'), (2, 'Tuesday', 'beta');");
        var enumCursor = enc.Encode("monday|alpha");
        var pEnum = await conn.ToCursorPagedListAsync<TypedCursorRow, DayOfWeek, string>(
            "SELECT Id, K1Text, K2Text FROM TypedItems WHERE (@Cursor1 IS NULL OR K2Text > @Cursor2) ORDER BY Id ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = enumCursor },
            r => (r.K1Enum, r.K2Text));
        pEnum.Should().ContainSingle(r => r.Id == 2);

        // Invalid enum value throws InvalidOperationException
        var badEnumCursor = enc.Encode("NotADay|alpha");
        Func<Task> badEnumAct = () => conn.ToCursorPagedListAsync<TypedCursorRow, DayOfWeek, string>(
            "SELECT Id, K1Text, K2Text FROM TypedItems LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = badEnumCursor },
            r => (r.K1Enum, r.K2Text));
        await badEnumAct.Should().ThrowAsync<InvalidOperationException>();
    }
}
