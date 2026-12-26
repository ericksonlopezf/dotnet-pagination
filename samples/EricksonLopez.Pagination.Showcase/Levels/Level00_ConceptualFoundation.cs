// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level00_ConceptualFoundation : ILevel
{
    public int LevelNumber => 0;
    public string Title => "Conceptual & Invariant Foundation (Offset vs. Count-Less vs. Keyset)";

    public async Task RunAsync()
    {
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level00_ConceptualFoundation));
        using var encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes());

        var sw = Stopwatch.StartNew();
        var countedOffset = await db.Products
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .ToPagedListAsync(new PaginationParameters(page: 5, pageSize: 10), countTotal: true);
        sw.Stop();
        long offsetTicks = sw.ElapsedTicks;

        sw.Restart();
        var lookaheadOffset = await db.Products
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .ToPagedListWithoutCountAsync(new PaginationParameters(page: 5, pageSize: 10));
        sw.Stop();
        long lookaheadTicks = sw.ElapsedTicks;

        sw.Restart();
        var firstKeyset = await db.Products
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = 10 }, cursorEncoder: encoder)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();

        var secondKeyset = await db.Products
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = 10, After = firstKeyset.EndCursor }, cursorEncoder: encoder)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();
        sw.Stop();
        long keysetTicks = sw.ElapsedTicks;

        if (countedOffset.TotalCount != 120 || countedOffset.Count != 10)
        {
            throw new InvalidOperationException("Counted offset page invariant failed.");
        }

        if (lookaheadOffset.TotalCount is not null || !lookaheadOffset.HasNextPage)
        {
            throw new InvalidOperationException("Count-less lookahead probe invariant failed.");
        }

        if (firstKeyset.Count != 10 || secondKeyset.Count != 10 || secondKeyset[0].Id <= firstKeyset[^1].Id)
        {
            throw new InvalidOperationException("Keyset monotonic seek invariant failed.");
        }

        Console.WriteLine($"  Counted Offset : page={countedOffset.Page}, count={countedOffset.Count}, total={countedOffset.TotalCount}, ticks={offsetTicks}");
        Console.WriteLine($"  Lookahead Probe: page={lookaheadOffset.Page}, count={lookaheadOffset.Count}, hasNext={lookaheadOffset.HasNextPage}, ticks={lookaheadTicks}");
        Console.WriteLine($"  Keyset Seek    : page1EndId={firstKeyset[^1].Id}, page2StartId={secondKeyset[0].Id}, ticks={keysetTicks}");
    }
}
