// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Csv;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.NoEmit;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Benchmarks;

public sealed class Percentile99Column : IColumn
{
    public string Id => "P99";
    public string ColumnName => "P99";
    public bool AlwaysShow => true;
    public ColumnCategory Category => ColumnCategory.Statistics;
    public int PriorityInCategory => 15;
    public bool IsNumeric => true;
    public UnitType UnitType => UnitType.Time;
    public string Legend => "99th percentile of all measurements";

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
    {
        var report = summary[benchmarkCase];
        if (report?.ResultStatistics == null)
        {
            return "NA";
        }

        var p99Ns = report.ResultStatistics.Percentiles.Percentile(99);
        return (p99Ns / 1_000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " us";
    }

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;
    public bool IsAvailable(Summary summary) => true;
}

public sealed class CpuTimePerOpColumn : IColumn
{
    public string Id => "CpuTimeUs";
    public string ColumnName => "CPU Time/Op";
    public bool AlwaysShow => true;
    public ColumnCategory Category => ColumnCategory.Custom;
    public int PriorityInCategory => 1;
    public bool IsNumeric => true;
    public UnitType UnitType => UnitType.Time;
    public string Legend => "Measured CPU execution time per operation";

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
    {
        var report = summary[benchmarkCase];
        if (report?.ResultStatistics == null)
        {
            return "NA";
        }

        return (report.ResultStatistics.Mean / 1_000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " us";
    }

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;
    public bool IsAvailable(Summary summary) => true;
}

public sealed class RedTeamBenchmarkConfig : ManualConfig
{
    public RedTeamBenchmarkConfig()
    {
        AddJob(Job.ShortRun
            .WithToolchain(InProcessNoEmitToolchain.Instance)
            .WithWarmupCount(2)
            .WithIterationCount(5)
            .WithInvocationCount(1)
            .WithUnrollFactor(1)
            .WithId("RedTeamInProcess"));
        AddDiagnoser(MemoryDiagnoser.Default);
        AddColumn(StatisticColumn.Mean);
        AddColumn(StatisticColumn.Median);
        AddColumn(StatisticColumn.P95);
        AddColumn(new Percentile99Column());
        AddColumn(new CpuTimePerOpColumn());
        AddColumn(StatisticColumn.OperationsPerSecond);
        AddExporter(JsonExporter.Full);
        AddExporter(JsonExporter.Brief);
        AddExporter(MarkdownExporter.GitHub);
        AddExporter(CsvExporter.Default);
    }
}

internal static class SqliteBenchmarkDatabaseHelper
{
    private static readonly object SyncLock = new();
    private static readonly System.Collections.Generic.Dictionary<int, string> CachedPaths = new();

    public static string EnsureDatabase(int rowCount)
    {
        lock (SyncLock)
        {
            if (CachedPaths.TryGetValue(rowCount, out var existing) && File.Exists(existing))
            {
                return existing;
            }

            var dbPath = Path.Combine(Path.GetTempPath(), $"el_pagination_bench_{rowCount}.sqlite");
            long minExpectedBytes = rowCount >= 10_000_000 ? 100_000_000L : (rowCount >= 1_000_000 ? 10_000_000L : 4096L);
            if (!File.Exists(dbPath) || new FileInfo(dbPath).Length < minExpectedBytes)
            {
                BuildDatabaseFile(dbPath, rowCount);
            }

            CachedPaths[rowCount] = dbPath;
            return dbPath;
        }
    }

    private static void BuildDatabaseFile(string dbPath, int rowCount)
    {
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();

        using (var pragmaCmd = conn.CreateCommand())
        {
            pragmaCmd.CommandText = @"
                PRAGMA page_size = 4096;
                PRAGMA journal_mode = OFF;
                PRAGMA synchronous = OFF;
                PRAGMA locking_mode = EXCLUSIVE;
                PRAGMA temp_store = MEMORY;
                PRAGMA cache_size = -131072;
                CREATE TABLE ""Users"" (
                    ""Id"" INTEGER NOT NULL PRIMARY KEY,
                    ""Name"" TEXT NOT NULL,
                    ""Age"" INTEGER NOT NULL
                );";
            pragmaCmd.ExecuteNonQuery();
        }

        using (var tx = conn.BeginTransaction())
        {
            using var seedCmd = conn.CreateCommand();
            seedCmd.Transaction = tx;
            seedCmd.CommandTimeout = 600;
            if (rowCount <= 1_000)
            {
                seedCmd.CommandText = @"
                    WITH RECURSIVE seq(x) AS (
                        SELECT 1
                        UNION ALL
                        SELECT x + 1 FROM seq WHERE x < @rowCount
                    )
                    INSERT INTO ""Users"" (""Id"", ""Name"", ""Age"")
                    SELECT x, 'User_' || x, x % 100 FROM seq;";
                seedCmd.Parameters.AddWithValue("@rowCount", rowCount);
            }
            else
            {
                int outerCount = rowCount / 1_000;
                seedCmd.CommandText = @"
                    WITH RECURSIVE
                        c1000(x) AS (SELECT 0 UNION ALL SELECT x + 1 FROM c1000 WHERE x < 999),
                        cOuter(y) AS (SELECT 0 UNION ALL SELECT y + 1 FROM cOuter WHERE y < @outerMax)
                    INSERT INTO ""Users"" (""Id"", ""Name"", ""Age"")
                    SELECT (cOuter.y * 1000 + c1000.x + 1),
                           'User_' || (cOuter.y * 1000 + c1000.x + 1),
                           (cOuter.y * 1000 + c1000.x + 1) % 100
                    FROM cOuter CROSS JOIN c1000;";
                seedCmd.Parameters.AddWithValue("@outerMax", outerCount - 1);
            }

            seedCmd.ExecuteNonQuery();
            tx.Commit();
        }
    }
}

[Config(typeof(RedTeamBenchmarkConfig))]
public class RedTeamDatasetScaleBenchmarks
{
    private const int PageSize = 10;
    private const string DapperOffsetSql =
        "SELECT \"Id\", \"Name\", \"Age\" FROM \"Users\" ORDER BY \"Id\" ASC LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__";
    private const string DapperKeysetSql =
        "SELECT \"Id\", \"Name\", \"Age\" FROM \"Users\" WHERE \"Id\" > COALESCE(@Cursor, 0) ORDER BY \"Id\" ASC LIMIT @__Pagination_Limit__";

    [Params(10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000)]
    public int DatasetSize { get; set; }

    private string _dbPath = string.Empty;
    private SqliteConnection _dapperConn = null!;
    private BenchmarkDbContext _dbContext = null!;
    private PaginationParameters _offsetParams;
    private CursorPaginationParameters _efKeysetParams;
    private CursorPaginationParameters _dapperKeysetParams;

    [GlobalSetup]
    public void Setup()
    {
        _dbPath = SqliteBenchmarkDatabaseHelper.EnsureDatabase(DatasetSize);
        var connStr = $"Data Source={_dbPath};Mode=ReadOnly;Cache=Shared";

        _dapperConn = new SqliteConnection(connStr);
        _dapperConn.Open();

        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseSqlite(connStr)
            .Options;
        _dbContext = new BenchmarkDbContext(options);

        var midPage = Math.Max(1, DatasetSize / (2 * PageSize));
        var seekAfterId = Math.Max(0, (midPage - 1) * PageSize);

        _offsetParams = new PaginationParameters { Page = midPage, PageSize = PageSize };
        _dapperKeysetParams = new CursorPaginationParameters
        {
            First = PageSize,
            After = seekAfterId > 0 ? HmacCursorEncoder.DevelopmentDefault.Encode(seekAfterId.ToString()) : null
        };

        var fingerprint = _dbContext.Users
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = PageSize })
            .Ascending(u => u.Id)
            .GetKeysetSchemaFingerprint();

        _efKeysetParams = new CursorPaginationParameters
        {
            First = PageSize,
            After = seekAfterId > 0
                ? HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{fingerprint}|{seekAfterId}")
                : null
        };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
        _dapperConn.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task<object> EfCore_Keyset_MidScale()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_efKeysetParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    [Benchmark]
    public async Task<object> EfCore_OffsetWithCount_MidScale()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offsetParams, countTotal: true);
    }

    [Benchmark]
    public async Task<object> Dapper_Keyset_MidScale()
    {
        return await _dapperConn.ToCursorPagedListAsync<TestEntity, int>(
            DapperKeysetSql,
            _dapperKeysetParams,
            u => u.Id,
            s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Benchmark]
    public async Task<object> Dapper_OffsetWithoutCount_MidScale()
    {
        return await _dapperConn.ToPagedListAsync<TestEntity>(
            DapperOffsetSql,
            _offsetParams,
            countTotal: false);
    }
}

[Config(typeof(RedTeamBenchmarkConfig))]
public class RedTeamOffsetDepthBenchmarks
{
    private const int PageSize = 10;
    private const string DapperOffsetSql =
        "SELECT \"Id\", \"Name\", \"Age\" FROM \"Users\" ORDER BY \"Id\" ASC LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__";
    private const string DapperKeysetSql =
        "SELECT \"Id\", \"Name\", \"Age\" FROM \"Users\" WHERE \"Id\" > COALESCE(@Cursor, 0) ORDER BY \"Id\" ASC LIMIT @__Pagination_Limit__";

    [Params(1, 10, 100, 1_000, 10_000, 100_000, 1_000_000)]
    public int PageNumber { get; set; }

    private SqliteConnection _dapperConn = null!;
    private BenchmarkDbContext _dbContext = null!;
    private PaginationParameters _offsetParams;
    private CursorPaginationParameters _efKeysetParams;
    private CursorPaginationParameters _dapperKeysetParams;

    [GlobalSetup]
    public void Setup()
    {
        var dbPath = SqliteBenchmarkDatabaseHelper.EnsureDatabase(10_000_000);
        var connStr = $"Data Source={dbPath};Mode=ReadOnly;Cache=Shared";

        _dapperConn = new SqliteConnection(connStr);
        _dapperConn.Open();

        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseSqlite(connStr)
            .Options;
        _dbContext = new BenchmarkDbContext(options);

        var seekAfterId = (PageNumber - 1) * PageSize;
        _offsetParams = new PaginationParameters { Page = PageNumber, PageSize = PageSize };

        _dapperKeysetParams = new CursorPaginationParameters
        {
            First = PageSize,
            After = seekAfterId > 0 ? HmacCursorEncoder.DevelopmentDefault.Encode(seekAfterId.ToString()) : null
        };

        var fingerprint = _dbContext.Users
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = PageSize })
            .Ascending(u => u.Id)
            .GetKeysetSchemaFingerprint();

        _efKeysetParams = new CursorPaginationParameters
        {
            First = PageSize,
            After = seekAfterId > 0
                ? HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{fingerprint}|{seekAfterId}")
                : null
        };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
        _dapperConn.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task<object> EfCore_Keyset_AtDepth()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_efKeysetParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    [Benchmark]
    public async Task<object> EfCore_OffsetSkip_AtDepth()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offsetParams, countTotal: false);
    }

    [Benchmark]
    public async Task<object> Dapper_Keyset_AtDepth()
    {
        return await _dapperConn.ToCursorPagedListAsync<TestEntity, int>(
            DapperKeysetSql,
            _dapperKeysetParams,
            u => u.Id,
            s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Benchmark]
    public async Task<object> Dapper_OffsetSkip_AtDepth()
    {
        return await _dapperConn.ToPagedListAsync<TestEntity>(
            DapperOffsetSql,
            _offsetParams,
            countTotal: false);
    }
}
