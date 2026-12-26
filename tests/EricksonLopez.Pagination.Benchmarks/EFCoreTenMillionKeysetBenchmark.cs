// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace EricksonLopez.Pagination.Benchmarks;

[MemoryDiagnoser]
public class EFCoreTenMillionKeysetBenchmark
{
    private const int PageSize = 100;
    private const int Depth100K = 100_000;
    private const int Depth1M = 1_000_000;
    private const int Depth10M = 10_000_000;

    private PostgreSqlContainer _postgreSqlContainer = null!;
    private BenchmarkDbContext _dbContext = null!;

    private CursorPaginationParameters _page1Params;
    private CursorPaginationParameters _depth100KParams;
    private CursorPaginationParameters _depth1MParams;
    private CursorPaginationParameters _depth10MParams;

    private PaginationParameters _offset100KParams;
    private PaginationParameters _offset1MParams;

    [GlobalSetup]
    public void Setup()
    {
        _postgreSqlContainer = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("benchmark_10m_db")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

        _postgreSqlContainer.StartAsync().GetAwaiter().GetResult();

        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .Options;

        _dbContext = new BenchmarkDbContext(options);
        _dbContext.Database.EnsureCreated();

        // Seed genuine 10,000,000-row dataset inside PostgreSQL via server-side generate_series (BENCH-001 remediation)
        _dbContext.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        _dbContext.Database.ExecuteSqlRaw(@"
            INSERT INTO ""Users"" (""Id"", ""Name"", ""Age"")
            SELECT gs, 'User ' || gs::text, (gs % 100)::integer
            FROM generate_series(1, 10000000) AS gs;");

        _dbContext.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Users_Id ON \"Users\" (\"Id\");");
        _dbContext.Database.ExecuteSqlRaw("ANALYZE \"Users\";");

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var fp = _dbContext.Users
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = PageSize })
            .Ascending(u => u.Id)
            .GetKeysetSchemaFingerprint();

        _page1Params = new CursorPaginationParameters { First = PageSize };
        _depth100KParams = new CursorPaginationParameters { First = PageSize, After = encoder.Encode($"M|v2|{fp}|{Depth100K}") };
        _depth1MParams = new CursorPaginationParameters { First = PageSize, After = encoder.Encode($"M|v2|{fp}|{Depth1M}") };
        _depth10MParams = new CursorPaginationParameters { First = PageSize, After = encoder.Encode($"M|v2|{fp}|{Depth10M - PageSize}") };

        _offset100KParams = new PaginationParameters { Page = Depth100K / PageSize, PageSize = PageSize };
        _offset1MParams = new PaginationParameters { Page = Depth1M / PageSize, PageSize = PageSize };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
        _postgreSqlContainer.StopAsync().GetAwaiter().GetResult();
        _postgreSqlContainer.DisposeAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Baseline: Keyset Page 1 (0 rows skipped).
    /// </summary>
    [Benchmark(Baseline = true)]
    public async Task<object> Keyset_Page1()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_page1Params)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    /// <summary>
    /// Keyset seek at depth 100,000 (O(log N) index seek).
    /// </summary>
    [Benchmark]
    public async Task<object> Keyset_Depth_100K()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_depth100KParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    /// <summary>
    /// Keyset seek at depth 1,000,000 (O(log N) index seek).
    /// </summary>
    [Benchmark]
    public async Task<object> Keyset_Depth_1M()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_depth1MParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    /// <summary>
    /// Keyset seek at depth 10,000,000 (O(log N) index seek).
    /// </summary>
    [Benchmark]
    public async Task<object> Keyset_Depth_10M()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .Keyset(_depth10MParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    /// <summary>
    /// Offset pagination at depth 100,000 (O(N) table scan).
    /// </summary>
    [Benchmark]
    public async Task<object> Offset_Depth_100K()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offset100KParams);
    }

    /// <summary>
    /// Offset pagination at depth 1,000,000 (O(N) table scan).
    /// </summary>
    [Benchmark]
    public async Task<object> Offset_Depth_1M()
    {
        return await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offset1MParams);
    }
}



