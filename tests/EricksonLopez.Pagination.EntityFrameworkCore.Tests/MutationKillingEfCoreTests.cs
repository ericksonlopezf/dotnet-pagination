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
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace EricksonLopez.Pagination.EntityFrameworkCore.Tests;

public sealed class MutationKillingEfCoreTests
{
    private sealed class SixteenPkEntity
    {
        public int K1 { get; set; }
        public int K2 { get; set; }
        public int K3 { get; set; }
        public int K4 { get; set; }
        public int K5 { get; set; }
        public int K6 { get; set; }
        public int K7 { get; set; }
        public int K8 { get; set; }
        public int K9 { get; set; }
        public int K10 { get; set; }
        public int K11 { get; set; }
        public int K12 { get; set; }
        public int K13 { get; set; }
        public int K14 { get; set; }
        public string K15 { get; set; } = string.Empty;
        public Guid K16 { get; set; }
        public int SortScore { get; set; }
    }

    private sealed class SeventeenPkEntity
    {
        public int K1 { get; set; }
        public int K2 { get; set; }
        public int K3 { get; set; }
        public int K4 { get; set; }
        public int K5 { get; set; }
        public int K6 { get; set; }
        public int K7 { get; set; }
        public int K8 { get; set; }
        public int K9 { get; set; }
        public int K10 { get; set; }
        public int K11 { get; set; }
        public int K12 { get; set; }
        public int K13 { get; set; }
        public int K14 { get; set; }
        public int K15 { get; set; }
        public int K16 { get; set; }
        public int K17 { get; set; }
    }

    private sealed class ShadowPkEntity
    {
        public int GroupBucket { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class ShadowCompositeEntity
    {
        public string Label { get; set; } = string.Empty;
    }

    private sealed class AllTypesEntity
    {
        public int Id { get; set; }
        public long LongVal { get; set; }
        public string StringVal { get; set; } = string.Empty;
        public Guid GuidVal { get; set; }
        public DateTime DateTimeVal { get; set; }
        public DateTimeOffset DateTimeOffsetVal { get; set; }
        public decimal DecimalVal { get; set; }
        public double DoubleVal { get; set; }
        public float FloatVal { get; set; }
        public bool BoolVal { get; set; }
        public short ShortVal { get; set; }
        public byte ByteVal { get; set; }
        public DateOnly DateOnlyVal { get; set; }
        public TimeOnly TimeOnlyVal { get; set; }
        public TimeSpan TimeSpanVal { get; set; }
        public TestState EnumVal { get; set; }
    }

    private sealed class ViewDto
    {
        public int Id { get; set; }
    }

    private sealed class MkDbContext : DbContext
    {
        public MkDbContext(DbContextOptions<MkDbContext> options) : base(options) { }

        public DbSet<SixteenPkEntity> SixteenPks => Set<SixteenPkEntity>();
        public DbSet<SeventeenPkEntity> SeventeenPks => Set<SeventeenPkEntity>();
        public DbSet<ShadowPkEntity> ShadowPks => Set<ShadowPkEntity>();
        public DbSet<ShadowCompositeEntity> ShadowComposites => Set<ShadowCompositeEntity>();
        public DbSet<AllTypesEntity> AllTypes => Set<AllTypesEntity>();
        public DbSet<ViewDto> Views => Set<ViewDto>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SixteenPkEntity>().HasKey(e => new
            {
                e.K1,
                e.K2,
                e.K3,
                e.K4,
                e.K5,
                e.K6,
                e.K7,
                e.K8,
                e.K9,
                e.K10,
                e.K11,
                e.K12,
                e.K13,
                e.K14,
                e.K15,
                e.K16
            });

            modelBuilder.Entity<SeventeenPkEntity>().HasKey(e => new
            {
                e.K1,
                e.K2,
                e.K3,
                e.K4,
                e.K5,
                e.K6,
                e.K7,
                e.K8,
                e.K9,
                e.K10,
                e.K11,
                e.K12,
                e.K13,
                e.K14,
                e.K15,
                e.K16,
                e.K17
            });

            modelBuilder.Entity<ShadowPkEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowPkEntity>().HasKey("ShadowId");

            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowA");
            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowB");
            modelBuilder.Entity<ShadowCompositeEntity>().HasKey("ShadowA", "ShadowB");

            modelBuilder.Entity<ViewDto>().HasNoKey().ToView("V_Views");
        }
    }

    private static async Task<(SqliteConnection Conn, MkDbContext Ctx)> CreateCtxAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var opts = new DbContextOptionsBuilder<MkDbContext>().UseSqlite(conn).Options;
        var ctx = new MkDbContext(opts);
        await ctx.Database.EnsureCreatedAsync();
        return (conn, ctx);
    }

    // QueryableOptimizedExtensions (Kills 58 NoCoverage + 21 Survived)

    [Fact]
    public async Task DeferredPagination_16ColCompositePk_ShadowPk_Threshold_Empty_And_Duplicates()
    {
        var (conn, ctx) = await CreateCtxAsync();
        await using var _ = conn;
        await using var __ = ctx;

        // 1. Empty 16-col composite PK table with countTotal: true -> TotalCount == 0 fast path
        var emptyCounted = await ctx.SixteenPks
            .OrderBy(e => e.SortScore)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true);
        emptyCounted.TotalCount.Should().Be(0);
        emptyCounted.Should().BeEmpty();

        // Seed 5 rows of 16-col PK
        for (int i = 1; i <= 5; i++)
        {
            ctx.SixteenPks.Add(new SixteenPkEntity
            {
                K1 = i,
                K2 = i,
                K3 = i,
                K4 = i,
                K5 = i,
                K6 = i,
                K7 = i,
                K8 = i,
                K9 = i,
                K10 = i,
                K11 = i,
                K12 = i,
                K13 = i,
                K14 = i,
                K15 = $"S{i}",
                K16 = Guid.Parse($"00000000-0000-0000-0000-{i:D12}"),
                SortScore = 100 - i
            });
        }
        for (int i = 1; i <= 3; i++)
        {
            var sh = new ShadowPkEntity { GroupBucket = 1, Name = $"Sh{i}" };
            ctx.Entry(sh).Property("ShadowId").CurrentValue = i;
            ctx.ShadowPks.Add(sh);
        }
        ctx.SeventeenPks.Add(new SeventeenPkEntity { K1 = 1 });
        await ctx.SaveChangesAsync();

        // 2. 16-col composite PK with countTotal: true (exercises K1..K16 & GetSlot(0..15))
        var p16Counted = await ctx.SixteenPks
            .OrderBy(e => e.SortScore)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        p16Counted.TotalCount.Should().Be(5);
        p16Counted.Select(x => x.K1).Should().Equal(5, 4);

        // 3. 16-col composite PK with countTotal: false & HasNextPage == true & maxPageSize: null
        var p16NoCountHasNext = await ctx.SixteenPks
            .OrderBy(e => e.SortScore)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false, maxPageSize: null);
        p16NoCountHasNext.TotalCount.Should().BeNull();
        p16NoCountHasNext.HasNextPage.Should().BeTrue();
        p16NoCountHasNext.Select(x => x.K1).Should().Equal(5, 4);

        // 4. 16-col composite PK out-of-range empty page with countTotal: true preserves TotalCount == 5
        var p16EmptyOutOfRange = await ctx.SixteenPks
            .OrderBy(e => e.SortScore)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 10, PageSize = 2 }, countTotal: true);
        p16EmptyOutOfRange.Should().BeEmpty();
        p16EmptyOutOfRange.TotalCount.Should().Be(5);

        // 5. > 16 PK columns (17-col PK) falls back cleanly to standard ToPagedListAsync
        var p17 = await ctx.SeventeenPks
            .OrderBy(e => e.K1)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true);
        p17.Should().ContainSingle();

        // 6. Shadow PK entity triggers EF.Property<TKey>(param, pkProp.Name)
        var shadowPage = await ctx.ShadowPks
            .OrderByDescending(e => e.Name)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        shadowPage.TotalCount.Should().Be(3);
        shadowPage.Select(x => x.Name).Should().Equal("Sh3", "Sh2");

        // 6b. Composite Shadow PK entity triggers CompositeKeyWithItem<T> path in ToPagedListDeferredCompositeKeyAsync
        for (int i = 1; i <= 3; i++)
        {
            var sc = new ShadowCompositeEntity { Label = $"SC{i}" };
            ctx.Entry(sc).Property("ShadowA").CurrentValue = 1;
            ctx.Entry(sc).Property("ShadowB").CurrentValue = i;
            ctx.ShadowComposites.Add(sc);
        }
        await ctx.SaveChangesAsync();

        var shadowCompPage = await ctx.ShadowComposites
            .OrderByDescending(e => e.Label)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        shadowCompPage.TotalCount.Should().Be(3);
        shadowCompPage.Select(x => x.Label).Should().Equal("SC3", "SC2");

        // 7. Non-unique key selector exercises Queue<T> multi-item bucket in FetchEntitiesByKeysAsync
        var dupKeyPage = await ctx.ShadowPks
            .OrderBy(e => e.Name)
            .ToPagedListDeferredAsync(e => e.GroupBucket, new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false);
        dupKeyPage.Should().HaveCount(2);
        dupKeyPage.HasNextPage.Should().BeTrue();

        // 8. Threshold fallback (effectivePageSize > deferredMaxPageSize) & skip overflow on ToPagedListDeferredAsync<T>
        var thresholdFallback = await ctx.SixteenPks
            .OrderBy(e => e.K1)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 10 }, countTotal: true, deferredMaxPageSize: 2);
        thresholdFallback.Should().HaveCount(5);

        Func<Task> skipOverflow = () => ctx.SixteenPks
            .ToPagedListDeferredAsync(new PaginationParameters { Page = int.MaxValue, PageSize = 10 });
        await skipOverflow.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> nullSource = () => ((IQueryable<ShadowPkEntity>)null!)
            .ToPagedListDeferredAsync(new PaginationParameters());
        await nullSource.Should().ThrowAsync<ArgumentNullException>();
    }

    // QueryableExtensions (Oracle, QueryFilterDetectorVisitor, DbException)

    private sealed class MockScalarCmd : DbCommand
    {
        private readonly DbCommand _inner;
        private readonly object? _returnVal;
        private readonly Exception? _ex;
        public MockScalarCmd(DbCommand inner, object? returnVal, Exception? ex) { _inner = inner; _returnVal = returnVal; _ex = ex; }
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get => _inner.CommandText; set => _inner.CommandText = value ?? string.Empty; }
        public override int CommandTimeout { get => _inner.CommandTimeout; set => _inner.CommandTimeout = value; }
        public override CommandType CommandType { get => _inner.CommandType; set => _inner.CommandType = value; }
        public override bool DesignTimeVisible { get => _inner.DesignTimeVisible; set => _inner.DesignTimeVisible = value; }
        public override UpdateRowSource UpdatedRowSource { get => _inner.UpdatedRowSource; set => _inner.UpdatedRowSource = value; }
        protected override DbConnection? DbConnection { get => _inner.Connection; set => _inner.Connection = value; }
        protected override DbParameterCollection DbParameterCollection => _inner.Parameters;
        protected override DbTransaction? DbTransaction { get => _inner.Transaction; set => _inner.Transaction = (value as MockTx)?._inner ?? value; }
        public override void Cancel() => _inner.Cancel();
        public override int ExecuteNonQuery() => _inner.ExecuteNonQuery();
        public override object? ExecuteScalar() => _inner.ExecuteScalar();
        public override void Prepare() => _inner.Prepare();
        protected override DbParameter CreateDbParameter() => _inner.CreateParameter();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => _inner.ExecuteReader(behavior);
        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            if (CommandText != null && (CommandText.Contains("pg_class") || CommandText.Contains("dm_db_partition_stats") || CommandText.Contains("USER_TABLES") || CommandText.Contains("ALL_TABLES")))
            {
                if (_ex != null) throw _ex;
                return Task.FromResult(_returnVal);
            }
            return _inner.ExecuteScalarAsync(cancellationToken);
        }
    }

    private sealed class MockTx : DbTransaction
    {
        internal readonly DbTransaction _inner;
        private readonly DbConnection _conn;
        public MockTx(DbTransaction inner, DbConnection conn) { _inner = inner; _conn = conn; }
        public override IsolationLevel IsolationLevel => _inner.IsolationLevel;
        protected override DbConnection? DbConnection => _conn;
        public override void Commit() => _inner.Commit();
        public override void Rollback() => _inner.Rollback();
    }

    private sealed class MockApproxConn : DbConnection
    {
        private readonly DbConnection _inner;
        private readonly object? _returnVal;
        private readonly Exception? _ex;
        public MockApproxConn(DbConnection inner, object? returnVal, Exception? ex = null) { _inner = inner; _returnVal = returnVal; _ex = ex; }
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get => _inner.ConnectionString; set => _inner.ConnectionString = value ?? string.Empty; }
        public override string Database => _inner.Database;
        public override string DataSource => _inner.DataSource;
        public override string ServerVersion => _inner.ServerVersion;
        public override ConnectionState State => _inner.State;
        public override void ChangeDatabase(string databaseName) => _inner.ChangeDatabase(databaseName);
        public override void Close() => _inner.Close();
        public override void Open() => _inner.Open();
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new MockTx(_inner.BeginTransaction(isolationLevel), this);
        protected override DbCommand CreateDbCommand() => new MockScalarCmd(_inner.CreateCommand(), _returnVal, _ex);
    }

    private sealed class FakeNpgsqlProvider : IDatabaseProvider
    {
        public string Name => "Npgsql.EntityFrameworkCore.PostgreSQL";
        public bool IsConfigured(IDbContextOptions options) => true;
    }

    private sealed class FakeOracleProvider : IDatabaseProvider
    {
        public string Name => "Oracle.EntityFrameworkCore";
        public bool IsConfigured(IDbContextOptions options) => true;
    }

    private sealed class FilteredNpgsqlMockContext : DbContext
    {
        public bool ApplyQueryFilter { get; set; }
        public DbSet<ShadowPkEntity> Rows => Set<ShadowPkEntity>();
        public DbSet<ViewDto> Views => Set<ViewDto>();
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlite($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
            optionsBuilder.ReplaceService<IDatabaseProvider, FakeNpgsqlProvider>();
        }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShadowPkEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowPkEntity>().HasKey("ShadowId");

            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowA");
            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowB");
            modelBuilder.Entity<ShadowCompositeEntity>().HasKey("ShadowA", "ShadowB");
            if (ApplyQueryFilter)
            {
                modelBuilder.Entity<ShadowPkEntity>().HasQueryFilter(e => e.GroupBucket == 1);
            }
            modelBuilder.Entity<ViewDto>().HasNoKey().ToView("V_Views");
        }
    }

    private sealed class OracleMockContext : DbContext
    {
        public DbSet<ShadowPkEntity> Rows => Set<ShadowPkEntity>();
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlite($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
            optionsBuilder.ReplaceService<IDatabaseProvider, FakeOracleProvider>();
        }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShadowPkEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowPkEntity>().HasKey("ShadowId");

            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowA");
            modelBuilder.Entity<ShadowCompositeEntity>().Property<int>("ShadowB");
            modelBuilder.Entity<ShadowCompositeEntity>().HasKey("ShadowA", "ShadowB");
        }
    }

    [Fact]
    public async Task ApproximateCount_OracleProvider_Filters_SetOps_Transactions_And_DbNull()
    {
        // 1. FakeOracleProvider hits isOracle branch in GetTotalCountAsync
        await using (var oracleCtx = new OracleMockContext())
        {
            await oracleCtx.Database.EnsureCreatedAsync();
            oracleCtx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(oracleCtx.Database.GetDbConnection(), 88L), false);

            var oraclePage = await oracleCtx.Rows.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: true);
            oraclePage.TotalCount.Should().Be(88L);
        }

        // 2. QueryFilterDetectorVisitor + HasQueryFilter on FakeNpgsql must fall back to exact count (never returning bogus 999)
        await using (var npgCtx = new FilteredNpgsqlMockContext { ApplyQueryFilter = true })
        {
            await npgCtx.Database.EnsureCreatedAsync();
            for (int i = 1; i <= 4; i++)
            {
                var e = new ShadowPkEntity { GroupBucket = i <= 2 ? 1 : 2, Name = $"N{i}" };
                npgCtx.Entry(e).Property("ShadowId").CurrentValue = i;
                npgCtx.Rows.Add(e);
            }
            await npgCtx.SaveChangesAsync();

            npgCtx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(npgCtx.Database.GetDbConnection(), 999L), false);

            var qfPage = await npgCtx.Rows.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 10 }, useApproximateCount: true);
            qfPage.TotalCount.Should().Be(2);

            var unfilt = npgCtx.Rows.IgnoreQueryFilters();
            (await unfilt.Where(e => e.GroupBucket == 2).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);
            (await unfilt.Distinct().ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(4);
            (await unfilt.GroupBy(e => e.GroupBucket).Select(g => g.Key).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);
            Func<Task> distinctByAct = () => unfilt.DistinctBy(e => e.GroupBucket).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true);
            await distinctByAct.Should().ThrowAsync<InvalidOperationException>();
            (await unfilt.OrderBy(e => e.Name).Take(3).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);
            (await unfilt.OrderBy(e => e.Name).Skip(1).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);
            (await unfilt.Union(unfilt).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(4);
            (await unfilt.Intersect(unfilt).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(4);
            (await unfilt.Except(unfilt.Where(e => e.GroupBucket == 2)).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);
            (await unfilt.Concat(unfilt).ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(8);

            // Keyless view (GetTableName() == null) falls back to LongCountAsync (or empty)
            await npgCtx.Database.ExecuteSqlRawAsync("CREATE VIEW V_Views AS SELECT 1 AS Id;");
            (await npgCtx.Views.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(1);
        }

        // 3. Direct PostgreSql & SqlServer extensions with transaction, DBNull, null, -1, empty schema, and BuildRowValuePredicate
        await using (var ctx = new OracleMockContext())
        {
            await ctx.Database.EnsureCreatedAsync();
            var inner = ctx.Database.GetDbConnection();
            ctx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(inner, DBNull.Value), false);
            await using var tx = await ctx.Database.BeginTransactionAsync();

            (await PostgreSqlPaginationExtensions.GetApproximateCountAsync(ctx, "ShadowPks", "public")).Should().Be(0L);
            (await SqlServerPaginationExtensions.GetApproximateCountAsync(ctx, "ShadowPks", "")).Should().Be(0L);
            await tx.CommitAsync();

            ctx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(inner, -5L), false);
            (await PostgreSqlPaginationExtensions.GetApproximateCountAsync(ctx, "ShadowPks")).Should().Be(0L);
            (await SqlServerPaginationExtensions.GetSqlServerApproximateCountAsync(ctx, "ShadowPks")).Should().Be(0L);

            ctx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(inner, null), false);
            (await PostgreSqlPaginationExtensions.GetApproximateCountAsync(ctx, "ShadowPks")).Should().Be(0L);
            (await SqlServerPaginationExtensions.GetSqlServerApproximateCountAsync(ctx, "ShadowPks")).Should().Be(0L);
        }

        // BuildRowValuePredicate validation & forward/backward
        Action nullCols = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate(null!, new object[] { 1 }, false);
        Action nullVals = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate(new[] { "Id" }, null!, false);
        Action emptyCols = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate(Array.Empty<string>(), Array.Empty<object>(), false);
        Action mismatchCols = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate(new[] { "Id", "Name" }, new object[] { 1 }, false);
        Action badCol = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate(new[] { "Id;DROP" }, new object[] { 1 }, false);
        nullCols.Should().Throw<ArgumentNullException>();
        nullVals.Should().Throw<ArgumentNullException>();
        emptyCols.Should().Throw<ArgumentException>();
        mismatchCols.Should().Throw<ArgumentException>();
        badCol.Should().Throw<ArgumentException>();

        var (fwdSql, fwdParms) = PostgreSqlPaginationExtensions.BuildRowValuePredicate(new[] { "Bucket", "Id" }, new object[] { 1, 2 }, lessThan: false);
        fwdSql.Should().Be("(\"Bucket\", \"Id\") > (@__ksp_Bucket_0__, @__ksp_Id_1__)");
        fwdParms.Should().HaveCount(2);

        var (bwdSql, _) = PostgreSqlPaginationExtensions.BuildRowValuePredicate(new[] { "Bucket", "Id" }, new object[] { 1, 2 }, lessThan: true);
        bwdSql.Should().Be("(\"Bucket\", \"Id\") < (@__ksp_Bucket_0__, @__ksp_Id_1__)");
    }

    // KeysetBuilder All Primitive Closure Branches & Streaming Guards

    [Fact]
    public async Task KeysetBuilder_AllPrimitiveValueTypes_AndStreamingAndSortByGuards()
    {
        var (conn, ctx) = await CreateCtxAsync();
        await using var _ = conn;
        await using var __ = ctx;

        var baseDate = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 1; i <= 3; i++)
        {
            ctx.AllTypes.Add(new AllTypesEntity
            {
                Id = i,
                LongVal = i * 100L,
                StringVal = $"V{i}",
                GuidVal = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"),
                DateTimeVal = baseDate.AddMinutes(i),
                DateTimeOffsetVal = new DateTimeOffset(baseDate.AddMinutes(i)),
                DecimalVal = i * 1.5m,
                DoubleVal = i * 2.5d,
                FloatVal = i * 3.5f,
                BoolVal = i > 1,
                ShortVal = (short)(i * 10),
                ByteVal = (byte)i,
                DateOnlyVal = new DateOnly(2026, 1, i),
                TimeOnlyVal = new TimeOnly(10, i, 0),
                TimeSpanVal = TimeSpan.FromMinutes(i),
                EnumVal = i == 1 ? TestState.One : TestState.Two
            });
        }
        await ctx.SaveChangesAsync();

        // Exercise BoxField fast paths across int, long, string, Guid, DateTime, decimal, double, float, bool, short, byte, DateOnly, TimeOnly, TimeSpan, Enum
        async Task AssertNextId<TProp>(System.Linq.Expressions.Expression<Func<AllTypesEntity, TProp>> sel)
        {
            var p1 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(sel).ToCursorPagedListAsync();
            var p2 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1, After = p1.EndCursor }).Ascending(sel).ToCursorPagedListAsync();
            p2[0].Id.Should().Be(2);
            var back = await ctx.AllTypes.Keyset(new CursorPaginationParameters { Last = 1, Before = p2.StartCursor }).Ascending(sel).ToCursorPagedListAsync();
            back[0].Id.Should().Be(1);
        }

        await AssertNextId(x => x.Id);
        await AssertNextId(x => x.LongVal);
        await AssertNextId(x => x.StringVal);
        await AssertNextId(x => x.GuidVal);
        await AssertNextId(x => x.DateTimeVal);
        await AssertNextId(x => x.DecimalVal);
        await AssertNextId(x => x.DoubleVal);
        await AssertNextId(x => x.FloatVal);
        await AssertNextId(x => x.ShortVal);
        await AssertNextId(x => x.ByteVal);
        await AssertNextId(x => x.DateOnlyVal);
        await AssertNextId(x => x.TimeOnlyVal);

        // TimeSpan BoxField exercise (SQLite throws NotSupportedException during query translation AFTER BoxField runs)
        var tsBuilder = ctx.AllTypes.Keyset(new CursorPaginationParameters()).Ascending(x => x.TimeSpanVal);
        var tsCursor = HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{tsBuilder.GetKeysetSchemaFingerprint()}|00:01:00");
        Func<Task> tsAct = () => ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1, After = tsCursor }).Ascending(x => x.TimeSpanVal).ToCursorPagedListAsync();
        await tsAct.Should().ThrowAsync<InvalidOperationException>();

        // bool + DateTimeOffset BoxField exercise (DateTimeOffset triggers SQLite translation throw AFTER BoxField runs)
        var boolP1 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.BoolVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        var boolP2 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1, After = boolP1.EndCursor }).Ascending(x => x.BoolVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        boolP2[0].Id.Should().Be(2);

        var dtoBuilder = ctx.AllTypes.Keyset(new CursorPaginationParameters()).Ascending(x => x.DateTimeOffsetVal);
        var dtoCursor = HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{dtoBuilder.GetKeysetSchemaFingerprint()}|2026-01-01T10:01:00.0000000+00:00");
        Func<Task> dtoAct = () => ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1, After = dtoCursor }).Ascending(x => x.DateTimeOffsetVal).ToCursorPagedListAsync();
        await dtoAct.Should().ThrowAsync<InvalidOperationException>();

        var p1ForBefore = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.Id).ToCursorPagedListAsync();

        // SortBy & Ascending/Descending whitelist + Streaming chunkSize <= 0 + Before-only streaming throw
        var allowed = new[] { "Id", "StringVal" };
        var whitelistOk = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 2 }).Ascending("StringVal", allowed).Descending("Id", allowed).ToCursorPagedListAsync();
        whitelistOk.Should().HaveCount(2);

        Action disallowed = () => ctx.AllTypes.Keyset(new CursorPaginationParameters()).Ascending("LongVal", allowed);
        disallowed.Should().Throw<InvalidOperationException>();

        Func<Task> zeroChunk = async () =>
        {
            await foreach (var _ in ctx.AllTypes.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 0))
            {
            }
        };
        await zeroChunk.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> beforeStream = async () =>
        {
            await foreach (var _ in ctx.AllTypes.Keyset(new CursorPaginationParameters { Before = p1ForBefore.EndCursor }).Ascending(x => x.Id).ToStreamingAsyncEnumerable())
            {
            }
        };
        await beforeStream.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task KeysetProjection_16Columns_And_DeferredExplicitKeyBranches_And_EnumSort()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<MkDbContext>().UseSqlite(conn).Options;
        await using var ctx = new MkDbContext(options);
        await ctx.Database.EnsureCreatedAsync();

        var g1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var g2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var g3 = Guid.Parse("33333333-3333-3333-3333-333333333333");

        ctx.SixteenPks.AddRange(
            new SixteenPkEntity { K1 = 1, K2 = 1, K3 = 1, K4 = 1, K5 = 1, K6 = 1, K7 = 1, K8 = 1, K9 = 1, K10 = 1, K11 = 1, K12 = 1, K13 = 1, K14 = 1, K15 = "a%b|c", K16 = g1, SortScore = 10 },
            new SixteenPkEntity { K1 = 1, K2 = 1, K3 = 1, K4 = 1, K5 = 1, K6 = 1, K7 = 1, K8 = 1, K9 = 1, K10 = 1, K11 = 1, K12 = 1, K13 = 1, K14 = 1, K15 = "b", K16 = g2, SortScore = 20 },
            new SixteenPkEntity { K1 = 1, K2 = 1, K3 = 1, K4 = 1, K5 = 1, K6 = 1, K7 = 1, K8 = 1, K9 = 1, K10 = 1, K11 = 1, K12 = 1, K13 = 1, K14 = 1, K15 = "c", K16 = g3, SortScore = 30 });

        ctx.AllTypes.AddRange(
            new AllTypesEntity { Id = 1, EnumVal = TestState.One, StringVal = "A", DateTimeVal = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new AllTypesEntity { Id = 2, EnumVal = TestState.Two, StringVal = "B", DateTimeVal = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
            new AllTypesEntity { Id = 3, EnumVal = TestState.Two, StringVal = "C", DateTimeVal = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) });
        await ctx.SaveChangesAsync();

        // 16-column keyset with server-side selector projection (exercises KeysetProjection<T>.C1..C16 + GetCursorProjection)
        KeysetBuilder<SixteenPkEntity> Make16Builder(CursorPaginationParameters p) =>
            ctx.SixteenPks.Keyset(p)
                .Ascending(x => x.K1).Ascending(x => x.K2).Ascending(x => x.K3).Ascending(x => x.K4)
                .Ascending(x => x.K5).Ascending(x => x.K6).Ascending(x => x.K7).Ascending(x => x.K8)
                .Ascending(x => x.K9).Ascending(x => x.K10).Ascending(x => x.K11).Ascending(x => x.K12)
                .Ascending(x => x.K13).Ascending(x => x.K14).Ascending(x => x.K15).Ascending(x => x.K16);

        var projP1 = await Make16Builder(new CursorPaginationParameters { First = 1 })
            .ToCursorPagedListAsync(e => new { e.K15, e.SortScore });
        projP1.Should().ContainSingle(r => r.SortScore == 10);
        projP1.HasNextPage.Should().BeTrue();

        var projP2 = await Make16Builder(new CursorPaginationParameters { First = 1, After = projP1.EndCursor })
            .ToCursorPagedListAsync(e => new { e.K15, e.SortScore });
        projP2.Should().ContainSingle(r => r.SortScore == 20);

        var projBack = await Make16Builder(new CursorPaginationParameters { Last = 1, Before = projP2.StartCursor })
            .ToCursorPagedListAsync(e => new { e.K15, e.SortScore });
        projBack.Should().ContainSingle(r => r.SortScore == 10);

        // Enum keyset sorting (exercises IsEnum branch in BuildComparison / BuildComparisonOrEqual / BuildCompositePredicate)
        var enumP1 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        var enumP2 = await ctx.AllTypes.Keyset(new CursorPaginationParameters { First = 1, After = enumP1.EndCursor })
            .Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        enumP2[0].Id.Should().Be(2);

        // Explicit keySelector ToPagedListDeferredAsync<T, TKey> full branch coverage
        Func<Task> nullSource = () => ((IQueryable<AllTypesEntity>)null!).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 2 });
        Func<Task> nullKeySel = () => ctx.AllTypes.ToPagedListDeferredAsync<AllTypesEntity, int>(null!, new PaginationParameters { Page = 1, PageSize = 2 });
        Func<Task> overflowExplicit = () => ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = int.MaxValue, PageSize = 10 }, maxPageSize: null, deferredMaxPageSize: 50);
        Func<Task> overflowAuto = () => ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(new PaginationParameters { Page = int.MaxValue, PageSize = 10 }, maxPageSize: null, deferredMaxPageSize: 50);
        await nullSource.Should().ThrowAsync<ArgumentNullException>();
        await nullKeySel.Should().ThrowAsync<ArgumentNullException>();
        await overflowExplicit.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await overflowAuto.Should().ThrowAsync<ArgumentOutOfRangeException>();

        // Fallback when effectivePageSize > deferredMaxPageSize (both auto and explicit key overloads)
        var fallbackAuto = await ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 10 }, deferredMaxPageSize: 2);
        var fallbackExplicit = await ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 10 }, deferredMaxPageSize: 2);
        fallbackAuto.Should().HaveCount(3);
        fallbackExplicit.Should().HaveCount(3);

        // Counted empty table, out-of-range page, and countTotal: false lookahead branches
        var emptyExplicit = await ctx.AllTypes.Where(x => x.Id > 999).OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        emptyExplicit.TotalCount.Should().Be(0);

        var pastEndExplicit = await ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 99, PageSize = 2 }, countTotal: true);
        pastEndExplicit.Should().BeEmpty();
        pastEndExplicit.TotalCount.Should().Be(3);

        var noCountEmpty = await ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 99, PageSize = 2 }, countTotal: false);
        noCountEmpty.Should().BeEmpty();
        noCountEmpty.HasNextPage.Should().BeFalse();

        var noCountMore = await ctx.AllTypes.OrderBy(x => x.Id).ToPagedListDeferredAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false);
        noCountMore.Select(x => x.Id).Should().Equal(1, 2);
        noCountMore.HasNextPage.Should().BeTrue();

        // Duplicate-key on shadow property exercises Queue<T> branch inside UsesEfProperty path in FetchEntitiesByKeysAsync
        for (int i = 1; i <= 3; i++)
        {
            var sc = new ShadowCompositeEntity { Label = $"SC{i}" };
            ctx.Entry(sc).Property("ShadowA").CurrentValue = 1;
            ctx.Entry(sc).Property("ShadowB").CurrentValue = i;
            ctx.ShadowComposites.Add(sc);
        }
        await ctx.SaveChangesAsync();

        var dupShadow = await ctx.ShadowComposites
            .OrderBy(e => e.Label)
            .ToPagedListDeferredAsync(e => EF.Property<int>(e, "ShadowA"), new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false);
        dupShadow.Select(x => x.Label).Should().Equal("SC1", "SC2");
        dupShadow.HasNextPage.Should().BeTrue();
    }

    private sealed class SixteenNullStringRow
    {
        public string S1 { get; set; } = string.Empty;
        public string S2 { get; set; } = string.Empty;
        public string S3 { get; set; } = string.Empty;
        public string S4 { get; set; } = string.Empty;
        public string S5 { get; set; } = string.Empty;
        public string S6 { get; set; } = string.Empty;
        public string S7 { get; set; } = string.Empty;
        public string S8 { get; set; } = string.Empty;
        public string S9 { get; set; } = string.Empty;
        public string S10 { get; set; } = string.Empty;
        public string S11 { get; set; } = string.Empty;
        public string S12 { get; set; } = string.Empty;
        public string S13 { get; set; } = string.Empty;
        public string S14 { get; set; } = string.Empty;
        public string S15 { get; set; } = string.Empty;
        public string S16 { get; set; } = string.Empty;
    }

    private sealed class NoOpConverter : System.ComponentModel.TypeConverter
    {
        public override bool CanConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object? ConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
            => new NoOpComparable(int.Parse((string)value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class PlainConverter : System.ComponentModel.TypeConverter
    {
        public override bool CanConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object? ConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
            => new PlainUncomparableStruct(int.Parse((string)value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [System.ComponentModel.TypeConverter(typeof(NoOpConverter))]
    private readonly struct NoOpComparable : IComparable<NoOpComparable>
    {
        public readonly int Val;
        public NoOpComparable(int v) => Val = v;
        public int CompareTo(NoOpComparable other) => Val.CompareTo(other.Val);
        public override string ToString() => Val.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    [System.ComponentModel.TypeConverter(typeof(PlainConverter))]
    private readonly struct PlainUncomparableStruct
    {
        public readonly int Val;
        public PlainUncomparableStruct(int v) => Val = v;
    }

    private sealed class NoOpRow
    {
        public int Id { get; set; }
        public NoOpComparable K1 { get; set; }
        public NoOpComparable K2 { get; set; }
        public PlainUncomparableStruct Bad { get; set; }
    }

    private sealed class NonFilteringAsyncProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        private readonly bool _ignoreWhere;
        public NonFilteringAsyncProvider(IQueryable<T> inner, bool ignoreWhere = false)
        {
            _inner = inner;
            _ignoreWhere = ignoreWhere;
        }
        public IQueryable CreateQuery(System.Linq.Expressions.Expression expression) => new NonFilteringAsyncQueryable<T>(_inner, this, _ignoreWhere);
        public IQueryable<TElement> CreateQuery<TElement>(System.Linq.Expressions.Expression expression)
        {
            if (_ignoreWhere &&
                typeof(TElement) == typeof(T) &&
                expression is System.Linq.Expressions.MethodCallExpression m &&
                m.Method.Name == nameof(Queryable.Where))
            {
                return (IQueryable<TElement>)(object)new NonFilteringAsyncQueryable<T>(_inner, this, _ignoreWhere);
            }
            var projected = _inner.Provider.CreateQuery<TElement>(expression);
            return new NonFilteringAsyncQueryable<TElement>(projected, new NonFilteringAsyncProvider<TElement>(projected, _ignoreWhere), _ignoreWhere);
        }
        public object? Execute(System.Linq.Expressions.Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(System.Linq.Expressions.Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(System.Linq.Expressions.Expression expression, CancellationToken cancellationToken = default)
        {
            var resType = typeof(TResult);
            if (resType.IsGenericType && resType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var innerType = resType.GetGenericArguments()[0];
                var val = _inner.Provider.Execute(expression);
                return (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(innerType).Invoke(null, new[] { val })!;
            }
            return _inner.Provider.Execute<TResult>(expression);
        }
    }

    private sealed class NonFilteringAsyncQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public NonFilteringAsyncQueryable(IQueryable<T> inner, IQueryProvider? provider = null, bool ignoreWhere = false)
        {
            _inner = inner;
            Provider = provider ?? new NonFilteringAsyncProvider<T>(inner, ignoreWhere);
        }
        public Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (var item in _inner) yield return item;
            await Task.CompletedTask;
        }
    }

    private sealed class InfraAsyncQueryProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider _inner;
        private readonly IServiceProvider _sp;
        private readonly bool _exposeInfra;
        public InfraAsyncQueryProvider(Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider inner, IServiceProvider sp, bool exposeInfra)
        {
            _inner = inner;
            _sp = sp;
            _exposeInfra = exposeInfra;
        }
        public IQueryable CreateQuery(System.Linq.Expressions.Expression expression) => _inner.CreateQuery(expression);
        public IQueryable<TElement> CreateQuery<TElement>(System.Linq.Expressions.Expression expression)
            => new InfraWrappedQueryable<TElement>(_inner.CreateQuery<TElement>(expression), _sp, _exposeInfra);
        public object? Execute(System.Linq.Expressions.Expression expression) => _inner.Execute(expression);
        public TResult Execute<TResult>(System.Linq.Expressions.Expression expression) => _inner.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(System.Linq.Expressions.Expression expression, CancellationToken cancellationToken = default)
            => _inner.ExecuteAsync<TResult>(expression, cancellationToken);
    }

    private sealed class InfraWrappedQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public IServiceProvider Instance { get; }
        public InfraWrappedQueryable(IQueryable<T> inner, IServiceProvider sp, bool exposeInfra = true)
        {
            _inner = inner;
            Instance = sp;
            Provider = new InfraAsyncQueryProvider<T>((Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)inner.Provider, sp, exposeInfra);
        }
        public Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class TestDbException : DbException
    {
        public TestDbException(string message) : base(message) { }
    }

    private sealed class UnfilteredNpgsqlMockContext : DbContext
    {
        private readonly string _connStr;
        public UnfilteredNpgsqlMockContext(string connStr) => _connStr = connStr;
        public DbSet<ShadowPkEntity> Rows => Set<ShadowPkEntity>();
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlite(_connStr);
            optionsBuilder.ReplaceService<IDatabaseProvider, FakeNpgsqlProvider>();
        }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShadowPkEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowPkEntity>().HasKey("ShadowId");
        }
    }

    [Fact]
    public async Task CoveragePush_Keyset16NullSlots_NonAdvancingStream_FallbackCompareTo_And_QueryableApproxBranches()
    {
        // 1. 16 null string columns -> exercises GetCursorProjection(null) + all 16 `p.C1..p.C16 ?? ""` null arms!
        var null16 = new NonFilteringAsyncQueryable<SixteenNullStringRow>(new[]
        {
            new SixteenNullStringRow
            {
                S1 = null!, S2 = null!, S3 = null!, S4 = null!,
                S5 = null!, S6 = null!, S7 = null!, S8 = null!,
                S9 = null!, S10 = null!, S11 = null!, S12 = null!,
                S13 = null!, S14 = null!, S15 = null!, S16 = null!
            }
        }.AsQueryable());

        var nullProj = await null16.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.S1).Ascending(x => x.S2).Ascending(x => x.S3).Ascending(x => x.S4)
            .Ascending(x => x.S5).Ascending(x => x.S6).Ascending(x => x.S7).Ascending(x => x.S8)
            .Ascending(x => x.S9).Ascending(x => x.S10).Ascending(x => x.S11).Ascending(x => x.S12)
            .Ascending(x => x.S13).Ascending(x => x.S14).Ascending(x => x.S15).Ascending(x => x.S16)
            .ToCursorPagedListAsync(e => e.S1);
        nullProj.Should().HaveCount(1);

        // Empty selector projection hits GetCursorProjection(null)
        var empty16 = new NonFilteringAsyncQueryable<SixteenNullStringRow>(Array.Empty<SixteenNullStringRow>().AsQueryable());
        var emptyProj = await empty16.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.S1)
            .ToCursorPagedListAsync(e => e.S1);
        emptyProj.Should().BeEmpty();
        emptyProj.StartCursor.Should().BeNull();
        emptyProj.EndCursor.Should().BeNull();

        // 2. Non-advancing stream with NonFilteringAsyncQueryable hits StreamBatchesAsync & AreKeyValuesEqual == true (lines 586, 588, 625-630)
        var dupStreamSource = new NonFilteringAsyncQueryable<NoOpRow>(
            new[] { new NoOpRow { Id = 1 }, new NoOpRow { Id = 1 } }.AsQueryable(),
            ignoreWhere: true);
        Func<Task> stalledStream = async () =>
        {
            await foreach (var _ in dupStreamSource.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).StreamBatchesAsync(1, CancellationToken.None))
            {
            }
        };
        await stalledStream.Should().ThrowAsync<InvalidOperationException>().WithMessage("*non-advancing*");

        // Value-type T hits `typeof(T).IsClass` false branch in ApplyNoTrackingIfSupported
        var valueStream = new NonFilteringAsyncQueryable<NoOpComparable>(new[] { new NoOpComparable(1) }.AsQueryable());
        var collected = new List<NoOpComparable>();
        await foreach (var item in valueStream.Keyset(new CursorPaginationParameters()).Ascending(x => x.Val).ToPagedAsyncEnumerable())
        {
            collected.Add(item);
        }
        collected.Should().HaveCount(1);

        // 3. CompareTo fallback in BuildComparison & BuildComparisonOrEqual is exercised by Guid/bool composite keyset
        var guidRows = new NonFilteringAsyncQueryable<AllTypesEntity>(new[]
        {
            new AllTypesEntity { Id = 1, BoolVal = false, GuidVal = Guid.Parse("11111111-1111-1111-1111-111111111111") },
            new AllTypesEntity { Id = 2, BoolVal = true, GuidVal = Guid.Parse("22222222-2222-2222-2222-222222222222") }
        }.AsQueryable());

        var bGuid = guidRows.Keyset(new CursorPaginationParameters()).Ascending(x => x.GuidVal).Ascending(x => x.BoolVal);
        var guidCursor = HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{bGuid.GetKeysetSchemaFingerprint()}|11111111-1111-1111-1111-111111111111|False");
        var guidNext = await guidRows.Keyset(new CursorPaginationParameters { First = 1, After = guidCursor })
            .Ascending(x => x.GuidVal).Ascending(x => x.BoolVal).ToCursorPagedListAsync();
        guidNext.Should().ContainSingle(r => r.Id == 2);

        // 4. QueryableExtensions GetTotalCountAsync branches: ICurrentDbContext null, HasFilteringOrSetOperation (Where/Distinct/Take/Skip/Union/etc.), approxCount <= 0, OverflowException, DbException
        var npgConnStr = $"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared";
        using var keeperConn = new SqliteConnection(npgConnStr);
        await keeperConn.OpenAsync();
        await using (var npgCtx = new UnfilteredNpgsqlMockContext(npgConnStr))
        {
            await npgCtx.Database.EnsureCreatedAsync();
            for (int i = 1; i <= 3; i++)
            {
                var e = new ShadowPkEntity { GroupBucket = i, Name = $"N{i}" };
                npgCtx.Entry(e).Property("ShadowId").CurrentValue = i;
                npgCtx.Rows.Add(e);
            }
            await npgCtx.SaveChangesAsync();

            var sp = ((IInfrastructure<IServiceProvider>)npgCtx.Rows).Instance;

            // ICurrentDbContext == null fallback
            var nullCtxSource = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows, new NullServiceProvider());
            var nullCtxPage = await nullCtxSource.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, useApproximateCount: true);
            nullCtxPage.TotalCount.Should().Be(3);

            // SetDbConnection with MockApproxConn returning -1L -> hits approxCount <= 0 fallback (line 746)
            using var swapConn = new SqliteConnection(npgConnStr);
            npgCtx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(swapConn, -1L), false);
            var negApprox = await npgCtx.Rows.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, useApproximateCount: true);
            negApprox.TotalCount.Should().Be(3);

            // HasFilteringOrSetOperation true branches via InfraWrappedQueryable (Where, Distinct, Take, Skip, Union, Intersect, Except, Concat)
            var filteredWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Where(x => x.GroupBucket >= 2), sp);
            (await filteredWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);

            var distinctWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Distinct(), sp);
            (await distinctWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);

            var unionWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Union(npgCtx.Rows), sp);
            (await unionWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);

            var intersectWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Intersect(npgCtx.Rows), sp);
            (await intersectWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);

            var exceptWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Except(npgCtx.Rows.Where(x => x.GroupBucket == 1)), sp);
            (await exceptWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);

            var concatWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.Concat(npgCtx.Rows), sp);
            (await concatWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(6);

            var takeWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.OrderBy(x => x.Name).Take(2), sp);
            (await takeWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);

            var skipWrapped = new InfraWrappedQueryable<ShadowPkEntity>(npgCtx.Rows.OrderBy(x => x.Name).Skip(1), sp);
            (await skipWrapped.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(2);

            // OverflowException & DbException fallbacks inside GetTotalCountAsync
            using var swapConn2 = new SqliteConnection(npgConnStr);
            npgCtx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(swapConn2, null, new OverflowException("overflow")), false);
            (await npgCtx.Rows.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);

            using var swapConn3 = new SqliteConnection(npgConnStr);
            npgCtx.Database.GetService<IRelationalConnection>().SetDbConnection(new MockApproxConn(swapConn3, null, new TestDbException("db err")), false);
            (await npgCtx.Rows.ToPagedListAsync(new PaginationParameters(), useApproximateCount: true)).TotalCount.Should().Be(3);
        }
    }
}
