// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public sealed class MutationKillingDapperRound2Tests
{
    private sealed class ItemRow
    {
        public int Id { get; set; }
        public int Bucket { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public string? NullableKey { get; set; }
        public string? NullableKey2 { get; set; }
    }

    private sealed class WindowRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public long TotalCount { get; set; }
    }

    private sealed class TypedScalarRow
    {
        public int Id { get; set; }
        public string KeyText { get; set; } = string.Empty;
        public DateTimeOffset KeyDto => DateTimeOffset.Parse(KeyText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        public DateTime KeyDt => DateTime.Parse(KeyText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        public DateOnly KeyDateOnly => DateOnly.Parse(KeyText, CultureInfo.InvariantCulture);
        public TimeOnly KeyTimeOnly => TimeOnly.Parse(KeyText, CultureInfo.InvariantCulture);
    }

    private sealed class PassThroughEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => opaqueCursor;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(opaqueCursor);
    }

    private sealed class NullEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => null;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
    }

    private sealed class ThrowingEncoder : ICursorEncoder
    {
        private readonly Exception _ex;
        public ThrowingEncoder(Exception ex) => _ex = ex;
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => throw _ex;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromException<string?>(_ex);
    }

    private sealed class RecordingFactory : ICursorPagedListFactory, IPagedListFactory
    {
        public bool? LastHasNextPageArg { get; private set; }

        public ICursorPagedList<T> CreateCursorPagedList<T>(
            IReadOnlyList<T> items, long? totalCount, string? startCursor, string? endCursor, bool hasPreviousPage, bool hasNextPage)
        {
            LastHasNextPageArg = hasNextPage;
            return new CursorPagedList<T>(items, startCursor, endCursor, hasPreviousPage, hasNextPage);
        }

        public IPagedList<T> CreatePagedList<T>(
            IReadOnlyList<T> items, long? totalCount, int page, int pageSize, bool? hasNextPage)
        {
            LastHasNextPageArg = hasNextPage;
            return totalCount.HasValue
                ? PagedList<T>.WithCount(items, new PaginationParameters { Page = page, PageSize = pageSize }, totalCount.Value)
                : PagedList<T>.WithoutCount(items, new PaginationParameters { Page = page, PageSize = pageSize }, hasNextPage ?? false);
        }
    }

    // Lightweight non-Sqlite DbConnection spy that records parameters sent to Dapper commands
    private sealed class SpySqlConnection : DbConnection
    {
        public Dictionary<string, object?> CapturedParameters { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<object[]> Rows { get; } = new();
        public Queue<List<object[]>>? BatchQueue { get; set; }
        public string[] ColumnNames { get; set; } = ["Id"];

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => "SpyDb";
        public override string DataSource => "SpySource";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => new SpyDbCommand(this);
    }

    private sealed class SpyDbCommand : DbCommand
    {
        private readonly SpySqlConnection _conn;
        private readonly SpyParamCollection _parameters = new();

        public SpyDbCommand(SpySqlConnection conn) => _conn = conn;

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get => _conn; set { } }
        protected override DbParameterCollection DbParameterCollection => _parameters;
        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel() { }
        public override int ExecuteNonQuery() => 0;
        public override object? ExecuteScalar() => null;
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new SpyDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            _conn.CapturedParameters.Clear();
            foreach (SpyDbParameter p in _parameters)
            {
                _conn.CapturedParameters[p.ParameterName] = p.Value;
            }
            var rows = _conn.BatchQueue is { Count: > 0 } ? _conn.BatchQueue.Dequeue() : _conn.Rows;
            return new SpyDataReader(_conn.ColumnNames, rows);
        }
    }

    private sealed class SpyDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;
        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;
        public override object? Value { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override int Size { get; set; }
        public override void ResetDbType() { }
    }

    private sealed class SpyParamCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _list = new();
        public override int Count => _list.Count;
        public override object SyncRoot => _list;
        public override int Add(object value) { _list.Add((DbParameter)value); return _list.Count - 1; }
        public override void AddRange(Array values) { foreach (var v in values) Add(v); }
        public override void Clear() => _list.Clear();
        public override bool Contains(object value) => _list.Contains((DbParameter)value);
        public override bool Contains(string value) => _list.Any(p => p.ParameterName == value);
        public override void CopyTo(Array array, int index) => ((ICollection)_list).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => _list.GetEnumerator();
        public override int IndexOf(object value) => _list.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => _list.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => _list.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _list.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _list.RemoveAt(index);
        public override void RemoveAt(string parameterName) => _list.RemoveAll(p => p.ParameterName == parameterName);
        protected override DbParameter GetParameter(int index) => _list[index];
        protected override DbParameter GetParameter(string parameterName) => _list[IndexOf(parameterName)];
        protected override void SetParameter(int index, DbParameter value) => _list[index] = value;
        protected override void SetParameter(string parameterName, DbParameter value) => _list[IndexOf(parameterName)] = value;
    }

    private sealed class SpyDataReader : DbDataReader
    {
        private readonly string[] _columns;
        private readonly List<object[]> _rows;
        private int _index = -1;

        public SpyDataReader(string[] columns, List<object[]> rows)
        {
            _columns = columns;
            _rows = rows;
        }

        public override int FieldCount => _columns.Length;
        public override bool HasRows => _rows.Count > 0;
        public override bool IsClosed => false;
        public override int RecordsAffected => 0;
        public override int Depth => 0;
        public override object this[int ordinal] => _rows[_index][ordinal];
        public override object this[string name] => _rows[_index][GetOrdinal(name)];
        public override bool Read() => ++_index < _rows.Count;
        public override Task<bool> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Read());
        public override bool NextResult() => false;
        public override string GetName(int ordinal) => _columns[ordinal];
        public override int GetOrdinal(string name) => Array.IndexOf(_columns, name);
        public override object GetValue(int ordinal) => _rows[_index][ordinal];
        public override Type GetFieldType(int ordinal) => typeof(object);
        public override string GetDataTypeName(int ordinal) => "object";
        public override bool IsDBNull(int ordinal) => _rows[_index][ordinal] is null or DBNull;
        public override int GetInt32(int ordinal) => Convert.ToInt32(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override long GetInt64(int ordinal) => Convert.ToInt64(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override string GetString(int ordinal) => Convert.ToString(_rows[_index][ordinal], CultureInfo.InvariantCulture) ?? string.Empty;
        public override bool GetBoolean(int ordinal) => Convert.ToBoolean(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override byte GetByte(int ordinal) => Convert.ToByte(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => 0;
        public override char GetChar(int ordinal) => Convert.ToChar(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => 0;
        public override DateTime GetDateTime(int ordinal) => Convert.ToDateTime(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override double GetDouble(int ordinal) => Convert.ToDouble(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override float GetFloat(int ordinal) => Convert.ToSingle(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override Guid GetGuid(int ordinal) => (Guid)_rows[_index][ordinal];
        public override short GetInt16(int ordinal) => Convert.ToInt16(_rows[_index][ordinal], CultureInfo.InvariantCulture);
        public override int GetValues(object[] values) { Array.Copy(_rows[_index], values, _columns.Length); return _columns.Length; }
        public override IEnumerator GetEnumerator() => _rows.GetEnumerator();
    }

    // SqlStatementAnalyzer Additional Mutant Killers

    [Theory]
    [InlineData("SELECT 'a'", false)]
    [InlineData("[WHERE] SELECT 1", false)]
    [InlineData("SELECT [a]]WHERE] FROM T", false)]
    [InlineData("SELECT [a] WHERE 1=1", true)]
    [InlineData("SELECT [col](SELECT 1 WHERE 1=1)", false)]
    [InlineData("SELECT $$x$$(SELECT 1 WHERE 1=1)", false)]
    [InlineData("SELECT /*c*/(SELECT 1 WHERE 1=1)", false)]
    [InlineData("SELECT ((1) WHERE 1=1)", false)]
    [InlineData("SELECT (1)(SELECT 1 WHERE 1=1)", false)]
    [InlineData("SELECT x(SELECT 1 WHERE 1=1)", false)]
    [InlineData("SELECT 1 - 1 WHERE Id = 1", true)]
    [InlineData("SELECT -1 WHERE Id = 1", true)]
    [InlineData("SELECT 1 -", false)]
    [InlineData("-- comment\nSELECT 1 WHERE Id = 1", true)]
    [InlineData("SELECT 1 /", false)]
    [InlineData("/* c */ SELECT 1 WHERE Id = 1", true)]
    [InlineData("SELECT * FROM T /* unclosed", false)]
    [InlineData("SELECT /* x/ WHERE 1=1 */ 1", false)]
    [InlineData("SELECT /*/* WHERE 1=1 */", false)]
    [InlineData("/**/ SELECT 1 WHERE 1=1", true)]
    [InlineData("SELECT $_$WHERE 1=1$_$ FROM T", false)]
    [InlineData("SELECT $abc", false)]
    [InlineData("SELECT $$$$ WHERE 1=1", true)]
    public void SqlStatementAnalyzer_KillLexicalAndBoundaryMutants(string sql, bool expectedHasWhere)
    {
        SqlStatementAnalyzer.HasTopLevelWhereClause(sql).Should().Be(expectedHasWhere);
    }

    [Fact]
    public void SqlStatementAnalyzer_KillTailIndexAndGroupByMutants()
    {
        SqlStatementAnalyzer.AppendCursorFilter("GROUP BY Id", "Id > 0")
            .Should().Be(" WHERE Id > 0 GROUP BY Id");

        SqlStatementAnalyzer.AppendCursorFilter("GROUP BY a HAVING COUNT(*) > 1", "Id > 0")
            .Should().Be(" WHERE Id > 0 GROUP BY a HAVING COUNT(*) > 1");

        SqlStatementAnalyzer.AppendCursorFilter("GROUP BY a GROUP BY b", "Id > 0")
            .Should().Be(" WHERE Id > 0 GROUP BY a GROUP BY b");

        SqlStatementAnalyzer.AppendCursorFilter("SELECT 1 FROM T GROUP BY", "Id > 0")
            .Should().Be("SELECT 1 FROM T WHERE Id > 0 GROUP BY");

        SqlStatementAnalyzer.AppendCursorFilter("SELECT 1 FROM T GROUP BY\nId", "Id > 0")
            .Should().Be("SELECT 1 FROM T WHERE Id > 0 GROUP BY\nId");
    }

    // CursorSqlBuilder Additional Mutant Killers

    [Fact]
    public void CursorSqlBuilder_ExactExceptionMessages_Boundaries_AndOperators_KillMutants()
    {
        var b = new CursorSqlBuilder();

        Action selectEmpty = () => b.Select("   ");
        selectEmpty.Should().Throw<ArgumentException>()
            .WithMessage("Select column list cannot be null or whitespace.*");

        // Exact length 2000 succeeds
        var exact2000 = string.Join(",", Enumerable.Range(1, 222).Select(i => $"Col{i:D5}")); // 222*8 + 221 = 1997
        exact2000 = exact2000 + ",A"; // 1999
        exact2000 = exact2000 + "B"; // 2000
        exact2000.Length.Should().Be(2000);
        new CursorSqlBuilder().Select(exact2000).Should().NotBeNull();

        Action select2001 = () => b.Select(new string('A', 2001));
        select2001.Should().Throw<ArgumentException>()
            .WithMessage("Select column list too long.*");

        Action selectBadCol = () => b.Select("Id, ;DROP");
        selectBadCol.Should().Throw<ArgumentException>()
            .WithMessage("Invalid column projection in SELECT list: ';DROP'.*");

        Action whereEmpty = () => b.Where("   ");
        whereEmpty.Should().Throw<ArgumentException>()
            .WithMessage("WHERE condition cannot be null or whitespace.*");

        Action where4001 = () => b.Where(new string('a', 4001));
        where4001.Should().Throw<ArgumentException>()
            .WithMessage("WHERE condition too long.*");

        Action whereNul = () => b.Where("Id\0 = 1");
        whereNul.Should().Throw<ArgumentException>()
            .WithMessage("WHERE condition contains NUL character.*");

        // Single-quoted and dollar-quoted keyword separation
        var unquotedSafe = new CursorSqlBuilder()
            .From("Orders")
            .Where("UN'x'ION = 1 AND UN$$y$$ION = 2")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 5 });
        unquotedSafe.Should().Contain("UN'x'ION = 1 AND UN$$y$$ION = 2");

        // Dollar-quote dialect & unterminated exact messages
        Action dollarSqlServer = () => new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.SqlServer)
            .Where("Tag = $$abc$$");
        dollarSqlServer.Should().Throw<ArgumentException>()
            .WithMessage("Dollar-quoted string literals are only supported for PostgreSQL dialect, not 'SqlServer'.*");

        Action dollarUnterminated = () => b.Where("Tag = $$unterminated");
        dollarUnterminated.Should().Throw<ArgumentException>()
            .WithMessage("Unterminated dollar-quoted string literal in WHERE condition.*");

        // Semicolon without forbidden keyword
        Action whereSemicolon = () => b.Where("Id = 1; Id = 2");
        whereSemicolon.Should().Throw<ArgumentException>()
            .WithMessage("Semicolons are not permitted in WHERE conditions.*");

        Action whereUnsafeChar = () => b.Where("Id = #1");
        whereUnsafeChar.Should().Throw<ArgumentException>()
            .WithMessage("Unsupported or unsafe character '#' in WHERE condition.*");

        Action whereLineComment = () => b.Where("Id = 1 -- comment");
        whereLineComment.Should().Throw<ArgumentException>()
            .WithMessage("SQL line comments are not permitted in WHERE conditions.*");

        Action whereOpenBlock = () => b.Where("Id = 1 /* comment");
        whereOpenBlock.Should().Throw<ArgumentException>()
            .WithMessage("SQL block comments are not permitted in WHERE conditions.*");

        Action whereCloseBlock = () => b.Where("Id = 1 */");
        whereCloseBlock.Should().Throw<ArgumentException>()
            .WithMessage("SQL block comments are not permitted in WHERE conditions.*");

        Action whereClosingParen = () => b.Where("Id = 1)");
        whereClosingParen.Should().Throw<ArgumentException>()
            .WithMessage("Unbalanced closing parenthesis in WHERE condition.*");

        Action whereUnterminatedQuote = () => b.Where("Name = 'open");
        whereUnterminatedQuote.Should().Throw<ArgumentException>()
            .WithMessage("Unterminated string literal in WHERE condition.*");

        Action whereOpenParen = () => b.Where("(Id = 1");
        whereOpenParen.Should().Throw<ArgumentException>()
            .WithMessage("Unbalanced parentheses in WHERE condition.*");

        Action whereKeyword = () => b.Where("Id = 1 UNION SELECT 1");
        whereKeyword.Should().Throw<ArgumentException>()
            .WithMessage("Forbidden SQL keyword detected in WHERE condition.*");

        // Trailing/leading '-', '/', '*' boundary checks in ValidateWhereCondition
        var opsSql = new CursorSqlBuilder()
            .From("Orders")
            .Where("-1 = 1 AND X = 1-")
            .OrderBy("Id")
            .Build(new CursorPaginationParameters { First = 5 });
        opsSql.Should().Contain("-1 = 1 AND X = 1-");

        new CursorSqlBuilder().Where("X = 1/").Should().NotBeNull();
        new CursorSqlBuilder().Where("X = 1*").Should().NotBeNull();

        // Column & parameter validation
        Action badOrderBy = () => new CursorSqlBuilder().OrderBy("Id; DROP");
        badOrderBy.Should().Throw<ArgumentException>();

        Action badCursorParam = () => new CursorSqlBuilder().WithParameters("@bad param", "@lim");
        Action badLimitParam = () => new CursorSqlBuilder().WithParameters("@cur", "@bad lim");
        badCursorParam.Should().Throw<ArgumentException>();
        badLimitParam.Should().Throw<ArgumentException>();

        // Where BEFORE UseDialect(SqlServer) triggers re-validation of _where
        Action whereThenSqlServer = () => new CursorSqlBuilder()
            .Where("Tag = $$abc$$")
            .UseDialect(DatabaseDialect.SqlServer);
        whereThenSqlServer.Should().Throw<ArgumentException>();

        // Empty CursorPaginationParameters builds forward ASC query
        var defaultParamsSql = new CursorSqlBuilder()
            .From("Orders")
            .OrderBy("Id", SortDirection.Ascending)
            .Build(new CursorPaginationParameters());
        defaultParamsSql.Should().Contain("ORDER BY Id ASC");
    }

    // DapperKeysetBuilder Additional Mutant Killers

    [Fact]
    public async Task DapperKeysetBuilder_Messages_PageBoundaries_TenantIsolation_AndMissingDecoders()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Items (Id INTEGER PRIMARY KEY, Bucket INTEGER NOT NULL, Code TEXT NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Items (Id, Bucket, Code) VALUES (1, 10, 'A'), (2, 10, 'B'), (3, 20, 'C');");

        var baseB = new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters());
        Action emptyCols = () => baseB.WithCursorColumns();
        Action emptyDecs = () => baseB.WithCursorDecoder();
        Action zeroDefault = () => baseB.WithDefaultPageSize(0);
        Action zeroMax = () => baseB.WithMaxPageSize(0);
        emptyCols.Should().Throw<ArgumentException>()
            .WithMessage("At least one cursor column selector must be provided.*");
        emptyDecs.Should().Throw<ArgumentException>()
            .WithMessage("At least one cursor decoder must be provided.*");
        zeroDefault.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("Default page size must be at least 1.*");
        zeroMax.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("Max page size must be at least 1.*");

        // Forward with default empty parameters -> ASC order, HasPreviousPage == false (kills isBackward || and After != "")
        var firstPage = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters())
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .ExecuteAsync();
        firstPage.Select(x => x.Id).Should().Equal(1, 2, 3);
        firstPage.HasPreviousPage.Should().BeFalse();

        // Forward with After == "" -> HasPreviousPage == false (kills After != null)
        var emptyAfter = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 2, After = "" })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .ExecuteAsync();
        emptyAfter.HasPreviousPage.Should().BeFalse();

        // Forward last page with non-empty After and hasMore == false -> HasPreviousPage == true (kills true ? hasMore : ... and IsNullOrEmpty)
        var enc = new PassThroughEncoder();
        var lastForward = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 5, After = "2" })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]))
            .WithEncoder(enc)
            .ExecuteAsync();
        lastForward.Select(x => x.Id).Should().Equal(3);
        lastForward.HasPreviousPage.Should().BeTrue();
        lastForward.HasNextPage.Should().BeFalse();

        // Backward with Last = 1 (After == null) and hasMore == true -> HasPreviousPage == true (kills false ? hasMore : ...)
        var lastOneBack = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { Last = 1 })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .ExecuteAsync();
        lastOneBack.Select(x => x.Id).Should().Equal(3);
        lastOneBack.HasPreviousPage.Should().BeTrue();

        // Single-column selector returning null produces empty string cursor, not "Stryker was here!"
        var nullSelPage = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1 })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(_ => null)
            .WithEncoder(enc)
            .ExecuteAsync();
        nullSelPage.StartCursor.Should().Be(string.Empty);

        // Tenant-A cursor rejected by Tenant-B (kills ComputeTenantFingerprint -> "")
        var tenantAPage = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1 })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithTenant("tenant-a")
            .ExecuteAsync();

        Func<Task> wrongTenant = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1, After = tenantAPage.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithTenant("tenant-b")
            .ExecuteAsync();
        await wrongTenant.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy v1 or unprefixed cursors are forbidden when multi-tenant isolation is active, or the cursor belongs to a different tenant.*");

        // Tenant cursor without WithTenant throws exact message
        Func<Task> tenantWithoutConfig = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1, After = tenantAPage.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .ExecuteAsync();
        await tenantWithoutConfig.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Tenant-scoped cursor cannot be decoded without WithTenant() configured.*");

        // Tampered/invalid cursor throws exact message
        Func<Task> formatError = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1, After = "bad" })
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithEncoder(new ThrowingEncoder(new FormatException("bad")))
            .ExecuteAsync();
        await formatError.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("The cursor format is invalid or has been tampered with.*");

        // Null-decoding encoder with tenant throws exact message
        Func<Task> nullDecodedWithTenant = () => new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 1, After = "any" })
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithEncoder(new NullEncoder())
            .WithTenant("tenant-a")
            .ExecuteAsync();
        await nullDecodedWithTenant.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy or unreadable cursors are forbidden when multi-tenant isolation is active.*");

        // Fewer decoders than columns (2 columns, 1 decoder): i=0 uses decoder, i=1 falls back to string
        var partialDecPage = await new DapperKeysetBuilder<ItemRow>(conn, new CursorPaginationParameters { First = 5, After = "10|A" })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Items")
            .OrderBy("Bucket")
            .ThenBy("Code")
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Code)
            .WithCursorDecoder(p => int.Parse(p[0]))
            .WithEncoder(enc)
            .ExecuteAsync();
        partialDecPage.Select(x => x.Id).Should().Equal(2, 3);
    }

    // SpyNonSqliteConnection: int.MaxValue & Non-Sqlite Normalization

    [Fact]
    public async Task SpyConnection_IntMaxValueLimit_And_DateTimeNormalization_KillMutants()
    {
        var spy = new SpySqlConnection();
        spy.ColumnNames = ["Id"];
        spy.Rows.Add([1]);

        // DapperKeysetBuilder int.MaxValue limit (via defaultPageSize + maxPageSize)
        await new DapperKeysetBuilder<ItemRow>(spy, new CursorPaginationParameters())
            .From("Items")
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithDefaultPageSize(int.MaxValue)
            .WithMaxPageSize(int.MaxValue)
            .ExecuteAsync();
        spy.CapturedParameters["__Pagination_Limit__"].Should().Be(int.MaxValue);

        // DbConnectionCursorExtensions single-key int.MaxValue limit
        await spy.ToCursorPagedListAsync<ItemRow, int>(
            "SELECT Id FROM Items",
            new CursorPaginationParameters(),
            x => x.Id,
            defaultPageSize: int.MaxValue,
            maxPageSize: int.MaxValue);
        spy.CapturedParameters["__Pagination_Limit__"].Should().Be(int.MaxValue);

        // DbConnectionCursorExtensions composite int.MaxValue limit
        await spy.ToCursorPagedListAsync<ItemRow, int, int>(
            "SELECT Id FROM Items",
            new CursorPaginationParameters(),
            x => (x.Id, x.Bucket),
            defaultPageSize: int.MaxValue,
            maxPageSize: int.MaxValue);
        spy.CapturedParameters["__Pagination_Limit__"].Should().Be(int.MaxValue);

        // Non-Sqlite connection keeps DateTime and DateTimeOffset as native objects (not ISO strings),
        // and ParseCursorValue<DateTime> preserves DateTimeKind.Utc via RoundtripKind
        var enc = new PassThroughEncoder();
        await spy.ToCursorPagedListAsync<ItemRow, DateTime>(
            "SELECT Id FROM Items",
            new CursorPaginationParameters { First = 5, After = "2026-01-01T10:00:00.0000000Z" },
            x => DateTime.UtcNow,
            cursorEncoder: enc);
        var dtCursorParam = spy.CapturedParameters["Cursor"].Should().BeOfType<DateTime>().Subject;
        dtCursorParam.Kind.Should().Be(DateTimeKind.Utc);
        dtCursorParam.Hour.Should().Be(10);

        await spy.ToCursorPagedListAsync<ItemRow, DateTimeOffset>(
            "SELECT Id FROM Items",
            new CursorPaginationParameters { First = 5, After = "2026-01-01T10:00:00.0000000+02:00" },
            x => DateTimeOffset.UtcNow,
            cursorEncoder: enc);
        spy.CapturedParameters["Cursor"].Should().BeOfType<DateTimeOffset>();
    }

    // DbConnectionCursorExtensions Composite Escaping, Formatting & Streaming

    [Fact]
    public async Task DbConnectionCursorExtensions_CompositeEscaping_SingleDateTypes_And_Streaming_KillMutants()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE CompItems (Id INTEGER PRIMARY KEY, K1 TEXT NOT NULL, K2 TEXT NOT NULL);");
        await conn.ExecuteAsync(
            "INSERT INTO CompItems (Id, K1, K2) VALUES (1, 'a%7C|1', 'b%25|2'), (2, 'c%7C|3', 'd%25|4'), (3, 'e%7C|5', 'f%25|6');");

        var enc = new PassThroughEncoder();

        // First page with After = null -> HasPreviousPage == false (kills After != "")
        var compPage1 = await conn.ToCursorPagedListAsync<ItemRow, string>(
            "SELECT Id, K1 AS Code FROM CompItems WHERE (@Cursor IS NULL OR K1 > @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 2 },
            x => x.Code,
            cursorEncoder: enc);
        compPage1.HasPreviousPage.Should().BeFalse();

        // Composite 2-key escaping on BOTH StartCursor and EndCursor (firstK1, firstK2, lastK1, lastK2) + round-trip decoding
        var comp2Page1 = await conn.ToCursorPagedListAsync<CompRow, string, string>(
            "SELECT Id, K1, K2 FROM CompItems WHERE (@Cursor1 IS NULL OR K1 > @Cursor1) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 2 },
            x => (x.K1, x.K2),
            cursorEncoder: enc);
        comp2Page1.StartCursor.Should().Be("a%257C%7C1|b%2525%7C2");
        comp2Page1.EndCursor.Should().Be("c%257C%7C3|d%2525%7C4");

        var comp2Page2 = await conn.ToCursorPagedListAsync<CompRow, string, string>(
            "SELECT Id, K1, K2 FROM CompItems WHERE (@Cursor1 IS NULL OR (K1 > @Cursor1 AND K2 > @Cursor2)) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 2, After = comp2Page1.EndCursor },
            x => (x.K1, x.K2),
            cursorEncoder: enc);
        comp2Page2.Select(x => x.Id).Should().Equal(3);

        // Single-key FormatCursorKey ("O") & SQLite DateTime / DateTimeOffset normalization
        await conn.ExecuteAsync("CREATE TABLE DateRows (Id INTEGER PRIMARY KEY, KeyText TEXT NOT NULL);");
        await conn.ExecuteAsync(
            "INSERT INTO DateRows (Id, KeyText) VALUES (1, '2026-01-01T10:00:00.0000000+00:00'), (2, '2026-01-02T10:00:00.0000000+00:00');");

        var dtoPage = await conn.ToCursorPagedListAsync<TypedScalarRow, DateTimeOffset>(
            "SELECT Id, KeyText FROM DateRows WHERE (@Cursor IS NULL OR KeyText > @Cursor) ORDER BY KeyText LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = "2026-01-01T10:00:00.0000000+00:00" },
            x => x.KeyDto,
            cursorEncoder: enc);
        dtoPage.Select(x => x.Id).Should().Equal(2);
        dtoPage.StartCursor.Should().Be("2026-01-02T10:00:00.0000000+00:00");

        // Unspecified DateTime on SQLite must NOT call ToUniversalTime()
        await conn.ExecuteAsync("DELETE FROM DateRows;");
        await conn.ExecuteAsync(
            "INSERT INTO DateRows (Id, KeyText) VALUES (1, '2026-01-01T10:00:00.0000000'), (2, '2026-01-01T11:00:00.0000000');");
        var dtUnspecifiedPage = await conn.ToCursorPagedListAsync<TypedScalarRow, DateTime>(
            "SELECT Id, KeyText FROM DateRows WHERE (@Cursor IS NULL OR KeyText > @Cursor) ORDER BY KeyText LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = "2026-01-01T10:00:00.0000000" },
            x => x.KeyDt,
            cursorEncoder: enc);
        dtUnspecifiedPage.Select(x => x.Id).Should().Equal(2);

        // DateOnly & TimeOnly FormatCursorKey ("O")
        await conn.ExecuteAsync("DELETE FROM DateRows;");
        await conn.ExecuteAsync("INSERT INTO DateRows (Id, KeyText) VALUES (1, '2026-01-05'), (2, '2026-01-06');");
        var dateOnlyPage = await conn.ToCursorPagedListAsync<TypedScalarRow, DateOnly>(
            "SELECT Id, KeyText FROM DateRows ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5 },
            x => x.KeyDateOnly,
            cursorEncoder: enc);
        dateOnlyPage.StartCursor.Should().Be("2026-01-05");

        await conn.ExecuteAsync("DELETE FROM DateRows;");
        await conn.ExecuteAsync("INSERT INTO DateRows (Id, KeyText) VALUES (1, '08:30:00.0000000'), (2, '09:30:00.0000000');");
        var timeOnlyPage = await conn.ToCursorPagedListAsync<TypedScalarRow, TimeOnly>(
            "SELECT Id, KeyText FROM DateRows ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5 },
            x => x.KeyTimeOnly,
            cursorEncoder: enc);
        timeOnlyPage.StartCursor.Should().Be("08:30:00.0000000");

        // ToCursorPagedAsyncEnumerable: maxPageSize clamping, custom encoder, and custom cursorDecoder
        var streamRows = new List<CompRow>();
        await foreach (var row in conn.ToCursorPagedAsyncEnumerable<CompRow, int>(
            "SELECT Id, K1, K2 FROM CompItems WHERE (@Cursor IS NULL OR Id > @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5, After = "prefix:1" },
            x => x.Id,
            cursorDecoder: s => int.Parse(s.Split(':')[1], CultureInfo.InvariantCulture),
            maxPageSize: 1,
            cursorEncoder: enc))
        {
            streamRows.Add(row);
        }
        streamRows.Select(x => x.Id).Should().Equal(2);

        // ToCursorPagedAsyncEnumerable with empty CursorPaginationParameters() (kills isBackward ||)
        var streamDefault = new List<CompRow>();
        await foreach (var row in conn.ToCursorPagedAsyncEnumerable<CompRow, int>(
            "SELECT Id, K1, K2 FROM CompItems ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters(),
            x => x.Id))
        {
            streamDefault.Add(row);
        }
        streamDefault.Should().HaveCount(3);

        // ToStreamingAsyncEnumerable 1-key & 2-key chunkSize ParamName == "chunkSize"
        Func<Task> badChunk1 = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<CompRow, int>(
                "SELECT Id, K1, K2 FROM CompItems LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Id,
                chunkSize: 0))
            {
            }
        };
        (await badChunk1.Should().ThrowAsync<ArgumentOutOfRangeException>()).Which.ParamName.Should().Be("chunkSize");

        Func<Task> badChunk2 = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<CompRow, int, string>(
                "SELECT Id, K1, K2 FROM CompItems LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Id,
                x => x.K1,
                chunkSize: 0))
            {
            }
        };
        (await badChunk2.Should().ThrowAsync<ArgumentOutOfRangeException>()).Which.ParamName.Should().Be("chunkSize");

        // ToStreamingAsyncEnumerable 1-key & 2-key with null initial cursor & null keys on first batch (kills hasCurrentCursor = true)
        var streamSpy1 = new SpySqlConnection
        {
            ColumnNames = ["Id", "NullableKey"],
            BatchQueue = new Queue<List<object[]>>([
                [new object[] { 1, DBNull.Value }],
                [],
            ]),
        };

        var nullStream1 = new List<ItemRow>();
        await foreach (var row in streamSpy1.ToStreamingAsyncEnumerable<ItemRow, string?>(
            "SELECT Id, NullableKey FROM NullKeys",
            new CursorPaginationParameters(),
            x => x.NullableKey,
            chunkSize: 1))
        {
            nullStream1.Add(row);
        }
        nullStream1.Should().ContainSingle(x => x.Id == 1);

        var streamSpy2 = new SpySqlConnection
        {
            ColumnNames = ["Id", "NullableKey", "NullableKey2"],
            BatchQueue = new Queue<List<object[]>>([
                [new object[] { 1, DBNull.Value, DBNull.Value }],
                [],
            ]),
        };

        var nullStream2 = new List<ItemRow>();
        await foreach (var row in streamSpy2.ToStreamingAsyncEnumerable<ItemRow, string?, string?>(
            "SELECT Id, NullableKey, NullableKey2 FROM NullKeys",
            new CursorPaginationParameters(),
            x => x.NullableKey,
            x => x.NullableKey2,
            chunkSize: 1))
        {
            nullStream2.Add(row);
        }
        nullStream2.Should().ContainSingle(x => x.Id == 1);

        // ToStreamingAsyncEnumerable 1-key & 2-key with After matching first batch boundary -> immediate stall (kills hasCurrentCursor = false)
        Func<Task> immediateStall1 = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<CompRow, int>(
                "SELECT Id, K1, K2 FROM CompItems WHERE Id = @Cursor LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters { After = "1" },
                x => x.Id,
                chunkSize: 1,
                cursorEncoder: enc))
            {
            }
        };
        await immediateStall1.Should().ThrowAsync<InvalidOperationException>();

        Func<Task> immediateStall2 = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<CompRow, int, string>(
                "SELECT Id, K1, K2 FROM CompItems WHERE Id = @Cursor1 AND K1 = @Cursor2 LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters { After = "1|a%257C%7C1" },
                x => x.Id,
                x => x.K1,
                chunkSize: 1,
                cursorEncoder: enc))
            {
            }
        };
        await immediateStall2.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Keyset streaming stalled because the batch boundary composite cursor keys did not advance. Ensure the ORDER BY includes a unique tie-breaker column.*");

        // 2-key ToStreamingAsyncEnumerable where Key1 stays equal (1 -> 1) while Key2 advances (10 -> 20) must succeed!
        await conn.ExecuteAsync("CREATE TABLE PairItems (Id INTEGER PRIMARY KEY, Bucket INTEGER NOT NULL, Seq INTEGER NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO PairItems (Id, Bucket, Seq) VALUES (1, 1, 10), (2, 1, 20);");

        var pairStream = new List<PairRow>();
        await foreach (var row in conn.ToStreamingAsyncEnumerable<PairRow, int, int>(
            "SELECT Id, Bucket, Seq FROM PairItems WHERE (@Cursor1 IS NULL OR Bucket > @Cursor1 OR (Bucket = @Cursor1 AND Seq > @Cursor2)) ORDER BY Bucket, Seq LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters(),
            x => x.Bucket,
            x => x.Seq,
            chunkSize: 1))
        {
            pairStream.Add(row);
        }
        pairStream.Select(x => x.Id).Should().Equal(1, 2);
    }

    private sealed class CompRow
    {
        public int Id { get; set; }
        public string K1 { get; set; } = string.Empty;
        public string K2 { get; set; } = string.Empty;
    }

    private sealed class PairRow
    {
        public int Id { get; set; }
        public int Bucket { get; set; }
        public int Seq { get; set; }
    }

    // DbConnectionPaginationExtensions Additional Mutant Killers

    [Fact]
    public async Task DbConnectionPaginationExtensions_HasNextPageArgs_EffectiveSkip_PageSizeParam_AndMessages()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Items (Id INTEGER PRIMARY KEY, Code TEXT NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Items (Id, Code) VALUES (1, 'A'), (2, 'B'), (3, 'C'), (4, 'D'), (5, 'E'), (6, 'F');");

        var factory = new RecordingFactory();

        // 1. ToPagedListAsync with totalCount == 0 passes hasNextPage: false
        var emptyTotal = await conn.ToPagedListAsync<ItemRow>(
            "SELECT 0; SELECT Id, Code FROM Items WHERE 1 = 0",
            new PaginationParameters { Page = 1, PageSize = 5 },
            countTotal: true,
            factory: factory);
        emptyTotal.Should().BeEmpty();
        factory.LastHasNextPageArg.Should().BeFalse();

        // 2. ToPagedListWithWindowCountAsync uses @__Pagination_PageSize__ + Page 1 empty + Page > 1 fallback + Page > 1 null fallback
        var windowSqlWithPageSize = "SELECT Id, Code, COUNT(*) OVER() AS TotalCount FROM Items WHERE Id > 999 ORDER BY Id LIMIT @__Pagination_PageSize__ OFFSET @__Pagination_Skip__";

        var emptyWinPage1 = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSqlWithPageSize,
            new PaginationParameters { Page = 1, PageSize = 2 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            factory: factory);
        emptyWinPage1.TotalCount.Should().Be(0);
        factory.LastHasNextPageArg.Should().BeFalse();

        var emptyWinFallback = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSqlWithPageSize,
            new PaginationParameters { Page = 2, PageSize = 2 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            fallbackCountSql: "SELECT COUNT(*) FROM Items",
            factory: factory);
        emptyWinFallback.TotalCount.Should().Be(6);
        factory.LastHasNextPageArg.Should().BeFalse();

        var emptyWinNoFallback = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            windowSqlWithPageSize,
            new PaginationParameters { Page = 2, PageSize = 2 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            fallbackCountSql: null,
            factory: factory);
        emptyWinNoFallback.TotalCount.Should().BeNull();
        emptyWinNoFallback.HasNextPage.Should().BeFalse();
        factory.LastHasNextPageArg.Should().BeFalse();

        // Non-empty query actually binding @__Pagination_PageSize__
        var nonEmptyWin = await conn.ToPagedListWithWindowCountAsync<ItemRow, WindowRow>(
            "SELECT Id, Code, COUNT(*) OVER() AS TotalCount FROM Items ORDER BY Id LIMIT @__Pagination_PageSize__ OFFSET @__Pagination_Skip__",
            new PaginationParameters { Page = 1, PageSize = 2 },
            r => new ItemRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount);
        nonEmptyWin.Select(x => x.Id).Should().Equal(1, 2);

        // 3. ToPagedAsyncEnumerable Page = 3, PageSize = 2 -> Skip = 4 (kills * vs /)
        var page3Stream = new List<ItemRow>();
        await foreach (var row in conn.ToPagedAsyncEnumerable<ItemRow>(
            "SELECT Id, Code FROM Items ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters { Page = 3, PageSize = 2 }))
        {
            page3Stream.Add(row);
        }
        page3Stream.Select(x => x.Id).Should().Equal(5, 6);

        // 4. Exact reserved parameter conflict message
        Func<Task> reserved = () => conn.ToPagedListAsync<ItemRow>(
            "SELECT 1; SELECT Id, Code FROM Items",
            new PaginationParameters(),
            param: new { __Pagination_Skip__ = 0 });
        await reserved.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("The param object contains the reserved pagination parameter name '__Pagination_Skip__'. Rename your parameter to avoid conflicts with the library's internal parameters: '__Pagination_Skip__', '__Pagination_PageSize__'.");
    }
}
