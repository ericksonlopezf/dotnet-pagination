// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Running;
using EricksonLopez.Pagination.Benchmarks.Benchmarks;
using EricksonLopez.Pagination.Benchmarks.Common;
using EricksonLopez.Pagination.Benchmarks.Database;
using EricksonLopez.Pagination.Benchmarks.Libraries;
using EricksonLopez.Pagination.Benchmarks.Seed;

namespace EricksonLopez.Pagination.Benchmarks.Runner;

static class Program
{
    static async Task Main(string[] args)
    {
        Console.WriteLine("Pagination Benchmark Runner (Multi-Engine)");
        
        var selectedEngines = ParseEngines(args);
        var noDocs = args.Any(a => string.Equals(a, "--no-docs", StringComparison.OrdinalIgnoreCase));
        Environment.SetEnvironmentVariable("BENCHMARK_ENGINES", string.Join(',', selectedEngines));
        var bdnArgs = FilterBenchmarkDotNetArgs(args);
        var targetCount = 1_000_000; // Standard 1M records for full benchmarks

        // 1. Seed Selected Databases
        foreach (var engine in selectedEngines)
        {
            try
            {
                await DatabaseSeeder.EnsureSeededAsync(engine, targetCount);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to seed {engine}: {ex.Message}");
                Console.WriteLine("Ensure the Docker containers are running.");
                return;
            }
        }

        // 3. Run Benchmarks
        Console.WriteLine("Starting BenchmarkDotNet...");
        if (bdnArgs.Length > 0)
        {
            _ = BenchmarkSwitcher.FromAssembly(typeof(OffsetPaginationBenchmark).Assembly).Run(bdnArgs);
        }
        else
        {
            _ = BenchmarkRunner.Run<OffsetPaginationBenchmark>();
            _ = BenchmarkRunner.Run<KeysetPaginationBenchmark>();
            _ = BenchmarkRunner.Run<TotalCountPaginationBenchmark>();
            _ = BenchmarkRunner.Run<FilterPaginationBenchmark>();
            _ = BenchmarkRunner.Run<SortPaginationBenchmark>();
            _ = BenchmarkRunner.Run<ProjectionPaginationBenchmark>();
        }

        // 4. Generate Docs
        if (!noDocs)
        {
            Console.WriteLine("Aggregating documentation...");
            MarkdownGenerator.Generate();
        }
    }

    private static DatabaseEngine[] ParseEngines(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--engines", StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => Enum.Parse<DatabaseEngine>(s, ignoreCase: true))
                    .ToArray();
            }
        }

        return Enum.GetValues<DatabaseEngine>();
    }

    private static string[] FilterBenchmarkDotNetArgs(string[] args)
    {
        var result = new System.Collections.Generic.List<string>(args.Length);
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--engines", StringComparison.OrdinalIgnoreCase))
            {
                i++; // skip value
                continue;
            }
            if (string.Equals(args[i], "--no-docs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            result.Add(args[i]);
        }
        return [.. result];
    }

}



