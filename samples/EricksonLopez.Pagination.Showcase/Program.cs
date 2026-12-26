// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Showcase.Levels;

namespace EricksonLopez.Pagination.Showcase;

public static class Program
{
    private static readonly ILevel[] Levels =
    [
        new Level00_ConceptualFoundation(),
        new Level01_QuickStart(),
        new Level02_ConfigurationAndAot(),
        new Level03_RealWorldDomainScenarios(),
        new Level04_PipelinesAndCompileTimeTooling(),
        new Level05_ExecutionMechanicsAndStreaming(),
        new Level06_FaultModelsAndRecovery(),
        new Level07_HighThroughputAndDapper(),
        new Level08_ExtensibilityAndSeams(),
        new Level09_EcosystemAdapters(),
        new Level10_EnterpriseReferenceArchitecture(),
        new Level11_ComprehensiveApiCoverageGate()
    ];

    public static async Task<int> Main(string[] args)
    {
        bool runAll = args.Any(static a =>
            a.Equals("--all", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-a", StringComparison.OrdinalIgnoreCase));

        if (runAll || Console.IsInputRedirected)
        {
            return await RunAllLevelsAsync().ConfigureAwait(false);
        }

        return await RunInteractiveMenuAsync().ConfigureAwait(false);
    }

    private static async Task<int> RunAllLevelsAsync()
    {
        var totalWatch = Stopwatch.StartNew();
        Console.WriteLine("================================================================================");
        Console.WriteLine(" EricksonLopez.Pagination Showcase — Automated Full Execution (--all)");
        Console.WriteLine("================================================================================");

        foreach (var level in Levels.OrderBy(static l => l.LevelNumber))
        {
            var levelWatch = Stopwatch.StartNew();
            Console.WriteLine($"\n[Level {level.LevelNumber:D2}] {level.Title}");
            try
            {
                await level.RunAsync().ConfigureAwait(false);
                levelWatch.Stop();
                Console.WriteLine($"[PASS] Level {level.LevelNumber:D2} completed in {levelWatch.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                levelWatch.Stop();
                Console.Error.WriteLine($"[FAIL] Level {level.LevelNumber:D2} failed after {levelWatch.ElapsedMilliseconds} ms: {ex}");
                return 1;
            }
        }

        totalWatch.Stop();
        Console.WriteLine("\n================================================================================");
        Console.WriteLine($" All {Levels.Length} levels passed in {totalWatch.ElapsedMilliseconds} ms.");
        Console.WriteLine("================================================================================");
        return 0;
    }

    private static async Task<int> RunInteractiveMenuAsync()
    {
        while (true)
        {
            if (!Console.IsOutputRedirected)
            {
                Console.Clear();
            }

            Console.WriteLine("================================================================================");
            Console.WriteLine(" EricksonLopez.Pagination Showcase — Interactive Menu");
            Console.WriteLine("================================================================================");
            foreach (var level in Levels.OrderBy(static l => l.LevelNumber))
            {
                Console.WriteLine($"  {level.LevelNumber,2}. {level.Title}");
            }
            Console.WriteLine("   A. Run all levels");
            Console.WriteLine("   Q. Quit");
            Console.Write("\nSelect option: ");

            string? input = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(input) || input.Equals("Q", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (input.Equals("A", StringComparison.OrdinalIgnoreCase))
            {
                int exitCode = await RunAllLevelsAsync().ConfigureAwait(false);
                if (exitCode != 0)
                {
                    return exitCode;
                }
            }
            else if (int.TryParse(input, out int selected))
            {
                var match = Levels.FirstOrDefault(l => l.LevelNumber == selected);
                if (match is not null)
                {
                    Console.WriteLine($"\n[Level {match.LevelNumber:D2}] {match.Title}");
                    await match.RunAsync().ConfigureAwait(false);
                }
                else
                {
                    Console.WriteLine($"Unknown level: {selected}");
                }
            }

            Console.WriteLine("\nPress Enter to continue...");
            Console.ReadLine();
        }
    }
}
