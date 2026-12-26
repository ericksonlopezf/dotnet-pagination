// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level05_ExecutionMechanicsAndStreaming : ILevel
{
    public int LevelNumber => 5;
    public string Title => "Execution Mechanics, Streaming, Batching & Keyset Partitioning";

    public async Task RunAsync()
    {
        using var encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes());
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level05_ExecutionMechanicsAndStreaming));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // 1. AsKeysetStreamAsync
        int streamCount = 0;
        await foreach (var item in db.Products.AsNoTracking().AsKeysetStreamAsync(p => p.Id, SortDirection.Ascending, batchSize: 25, cursorEncoder: encoder, cancellationToken: cts.Token))
        {
            streamCount++;
            if (streamCount >= 30) break;
        }

        // 2. KeysetBuilder.ToStreamingAsyncEnumerable & ToPagedAsyncEnumerable
        var builder = db.Products.AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = 10 }, cursorEncoder: encoder)
            .Ascending(p => p.Id);

        int builderStreamed = 0;
        await foreach (var _ in builder.ToStreamingAsyncEnumerable(chunkSize: 15, cancellationToken: cts.Token))
        {
            builderStreamed++;
            if (builderStreamed >= 20) break;
        }

        int singlePageStreamed = 0;
        await foreach (var _ in builder.ToPagedAsyncEnumerable().WithCancellation(cts.Token))
        {
            singlePageStreamed++;
        }

        // 3. Offset ToPagedListBatchedAsync & ToPagedAsyncEnumerable
        int batchTotal = 0;
        await foreach (var batch in db.Products.AsNoTracking().OrderBy(p => p.Id).ToPagedListBatchedAsync(batchSize: 40, cancellationToken: cts.Token))
        {
            batchTotal += batch.Count;
        }

        int offsetStreamed = 0;
        await foreach (var _ in db.Products.AsNoTracking().OrderBy(p => p.Id).ToPagedAsyncEnumerable(new PaginationParameters(1, 15)).WithCancellation(cts.Token))
        {
            offsetStreamed++;
        }

        // 4. SplitKeysetPartitionsAsync & PartitionByKeysetAsync (int and long)
        IReadOnlyList<KeysetPartition<int>> intParts = await db.Products.AsNoTracking().SplitKeysetPartitionsAsync(p => p.Id, partitionCount: 4, cursorEncoder: encoder, cancellationToken: cts.Token);
        Func<IQueryable<ShowcaseProduct>, Expression<Func<ShowcaseProduct, long>>, int, ICursorEncoder?, CancellationToken, Task<IReadOnlyList<KeysetPartition<long>>>> partitionLongFn = KeysetPartitioningExtensions.PartitionByKeysetAsync;
        IReadOnlyList<KeysetPartition<long>> longParts = await partitionLongFn(db.Products.AsNoTracking(), p => (long)p.Id, 3, encoder, cts.Token);

        // 5. ToPagedListDeferredAsync (both overloads)
        var deferred1 = await db.Products.AsNoTracking().OrderBy(p => p.Id).ToPagedListDeferredAsync(new PaginationParameters(2, 10), cancellationToken: cts.Token);
        var deferred2 = await db.Products.AsNoTracking().OrderBy(p => p.Id).ToPagedListDeferredAsync(p => p.Id, new PaginationParameters(2, 10), cancellationToken: cts.Token);

        if (streamCount != 30 || builderStreamed != 20 || singlePageStreamed != 10 || batchTotal != 120 ||
            offsetStreamed != 15 || intParts.Count == 0 || longParts.Count == 0 ||
            deferred1.Count != 10 || deferred2.Count != 10)
        {
            throw new InvalidOperationException("Streaming, batching, or partitioning count assertion failed.");
        }

        Console.WriteLine($"  Streams    : keysetStream={streamCount}, batchedTotal={batchTotal}, singlePage={singlePageStreamed}");
        Console.WriteLine($"  Partitions : int={intParts.Count}, long={longParts.Count}, deferred={deferred2.Count}");
    }
}
