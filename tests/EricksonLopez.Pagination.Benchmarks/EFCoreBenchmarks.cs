// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MR.EntityFrameworkCore.KeysetPagination;
using Testcontainers.PostgreSql;

namespace EricksonLopez.Pagination.Benchmarks;

[MemoryDiagnoser]
public class EFCoreBenchmarks
{
    private const int DatasetSize = 100_000;

    private const int PageSize = 100;

    /// <summary>Specifies the number of rows skipped to access page 50.</summary>
    private const int CursorOffset = (50 - 1) * PageSize; // = 4900

    private PostgreSqlContainer _postgreSqlContainer = null!;
    private BenchmarkDbContext _dbContext = null!;
    private PaginationParameters _offsetParams;

    [GlobalSetup]
    public void Setup()
    {
        _postgreSqlContainer = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("benchmark_db")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

        _postgreSqlContainer.StartAsync().GetAwaiter().GetResult();

        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .Options;

        _dbContext = new BenchmarkDbContext(options);
        _dbContext.Database.EnsureCreated();

        var users = new List<TestEntity>(DatasetSize);
        for (int i = 1; i <= DatasetSize; i++)
        {
            users.Add(new TestEntity { Id = i, Name = $"User {i}", Age = i % 100 });
        }
        _dbContext.Users.AddRange(users);
        _dbContext.SaveChanges();

        _offsetParams = new PaginationParameters { Page = 50, PageSize = PageSize };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
        _postgreSqlContainer.StopAsync().GetAwaiter().GetResult();
        _postgreSqlContainer.DisposeAsync().GetAwaiter().GetResult();
    }

    [Benchmark(Baseline = true)]
    public async Task<object> WarmStart_Offset()
    {
        return await _dbContext.Users
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offsetParams);
    }

    [Benchmark]
    public async Task<object> WarmStart_Keyset()
    {
        var fp = _dbContext.Users.AsNoTracking().Keyset(new CursorPaginationParameters { First = PageSize }).Ascending(u => u.Id).GetKeysetSchemaFingerprint();
        var cursor = HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{fp}|{CursorOffset}");
        var pagedParams = new CursorPaginationParameters { First = PageSize, After = cursor };
        return await _dbContext.Users
            .Keyset(pagedParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    [Benchmark]
    public async Task<object> WarmStart_MRKeyset()
    {
        return await _dbContext.Users
            .KeysetPaginateQuery(
                b => b.Ascending(x => x.Id),
                KeysetPaginationDirection.Forward,
                reference: new { Id = CursorOffset })
            .Take(PageSize)
            .ToListAsync();
    }

    [Benchmark]
    public async Task<object> WarmStart_XPagedList()
    {
        return await X.PagedList.EF.PagedListExtensions.ToPagedListAsync(
            _dbContext.Users.OrderBy(u => u.Id), 50, PageSize);
    }

    [Benchmark]
    public async Task<object> ColdStart_Offset()
    {
        // Use a new DbContext with a unique service provider to force model building and query compilation
        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .EnableServiceProviderCaching(false)
            .Options;

        using var ctx = new BenchmarkDbContext(options);
        return await ctx.Users
            .OrderBy(u => u.Id)
            .ToPagedListAsync(_offsetParams);
    }

    [Benchmark]
    public async Task<object> ColdStart_Keyset()
    {
        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .EnableServiceProviderCaching(false)
            .Options;

        using var ctx = new BenchmarkDbContext(options);
        var fp = ctx.Users.AsNoTracking().Keyset(new CursorPaginationParameters { First = PageSize }).Ascending(u => u.Id).GetKeysetSchemaFingerprint();
        var cursor = HmacCursorEncoder.DevelopmentDefault.Encode($"M|v2|{fp}|{CursorOffset}");
        var pagedParams = new CursorPaginationParameters { First = PageSize, After = cursor };
        return await ctx.Users
            .Keyset(pagedParams)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
    }

    [Benchmark]
    public async Task<object> ColdStart_MRKeyset()
    {
        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .EnableServiceProviderCaching(false)
            .Options;

        using var ctx = new BenchmarkDbContext(options);
        return await ctx.Users
            .KeysetPaginateQuery(
                b => b.Ascending(x => x.Id),
                KeysetPaginationDirection.Forward,
                reference: new { Id = CursorOffset })
            .Take(PageSize)
            .ToListAsync();
    }

    [Benchmark]
    public async Task<object> ColdStart_XPagedList()
    {
        var options = new DbContextOptionsBuilder<BenchmarkDbContext>()
            .UseNpgsql(_postgreSqlContainer.GetConnectionString())
            .EnableServiceProviderCaching(false)
            .Options;

        using var ctx = new BenchmarkDbContext(options);
        return await X.PagedList.EF.PagedListExtensions.ToPagedListAsync(
            ctx.Users.OrderBy(u => u.Id), 50, PageSize);
    }
}

public class BenchmarkDbContext : DbContext
{
    public BenchmarkDbContext(DbContextOptions<BenchmarkDbContext> options) : base(options) { }
    public DbSet<TestEntity> Users => Set<TestEntity>();
}




