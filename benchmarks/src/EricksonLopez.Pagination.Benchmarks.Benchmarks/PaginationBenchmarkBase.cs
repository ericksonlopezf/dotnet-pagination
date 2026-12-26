// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Order;
using EricksonLopez.Pagination.Benchmarks.Common;
using EricksonLopez.Pagination.Benchmarks.Database;
using EricksonLopez.Pagination.Benchmarks.Libraries;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Benchmarks.Benchmarks;

/// <summary>
/// Provides an abstract base class for multi-engine pagination benchmark suites.
/// </summary>
[MemoryDiagnoser]
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[RankColumn]
[MinColumn, MaxColumn, MeanColumn, MedianColumn]
public abstract class PaginationBenchmarkBase
{
    /// <summary>
    /// Gets the database context for benchmark execution.
    /// </summary>
    protected AppDbContext DbContext { get; private set; } = null!;
    
    /// <summary>
    /// Gets the dictionary of benchmark pagination provider implementations.
    /// </summary>
    protected Dictionary<string, IPaginationProvider> Providers { get; } = new();

    /// <summary>
    /// Gets or sets the page size parameter.
    /// </summary>
    [Params(10, 100)]
    public int PageSize { get; set; }
    
    /// <summary>
    /// Gets or sets the page number parameter.
    /// </summary>
    [Params(1, 100, 10000)]
    public int PageNumber { get; set; }

    /// <summary>
    /// Resolves target database engines from the <c>BENCHMARK_ENGINES</c> environment variable, defaulting to all five engines.
    /// </summary>
    public static IEnumerable<DatabaseEngine> GetTargetEngines()
    {
        var env = Environment.GetEnvironmentVariable("BENCHMARK_ENGINES");
        if (string.IsNullOrWhiteSpace(env))
        {
            return
            [
                DatabaseEngine.PostgreSQL,
                DatabaseEngine.SQLServer,
                DatabaseEngine.MySQL,
                DatabaseEngine.Oracle,
                DatabaseEngine.SQLite
            ];
        }

        var list = new List<DatabaseEngine>();
        foreach (var part in env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<DatabaseEngine>(part, ignoreCase: true, out var engine))
            {
                list.Add(engine);
            }
        }
        return list;
    }

    /// <summary>
    /// Gets or sets the database engine parameter.
    /// </summary>
    [ParamsSource(nameof(GetTargetEngines))]
    public DatabaseEngine Engine { get; set; }

    /// <summary>
    /// Initializes database contexts and registers provider implementations for the selected database engine.
    /// </summary>
    [GlobalSetup]
    public virtual void GlobalSetup()
    {
        var options = DbEngineFactory.CreateOptions(Engine);
            
        DbContext = new AppDbContext(options);

        Providers.Clear();
        Providers.Add("EricksonLopez", new EricksonLopezProvider());
        Providers.Add("RawSqlOffset", new RawSqlOffsetProvider());
        Providers.Add("RawSqlKeyset", new RawSqlKeysetProvider());
        Providers.Add("XPagedList", new XPagedListProvider());
        Providers.Add("Sieve", new SieveProvider());
        Providers.Add("MrKeyset", new MrEntityFrameworkCoreKeysetProvider());
        Providers.Add("Ardalis", new ArdalisSpecificationProvider());
    }

    /// <summary>
    /// Disposes the database context after benchmark execution.
    /// </summary>
    [GlobalCleanup]
    public void GlobalCleanup()
    {
        DbContext.Dispose();
    }
}
