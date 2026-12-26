// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level03_RealWorldDomainScenarios : ILevel
{
    public int LevelNumber => 3;
    public string Title => "Real-World Domain Scenarios (Multi-Tenant Keyset, Backward Seek & Projections)";

    public async Task RunAsync()
    {
        using var encoder = new HmacCursorEncoder(
            ShowcaseCryptoHelper.CreateEphemeralKeyBytes(),
            timeToLive: TimeSpan.FromMinutes(10),
            tenantContextProvider: static () => "tenant-alpha");

        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level03_RealWorldDomainScenarios));

        // 1. Multi-tenant keyset forward + backward pagination
        var page1 = await db.Products
            .AsNoTracking()
            .Where(p => p.TenantId == "tenant-alpha")
            .Keyset(new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Descending(p => p.Price)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();

        var page2 = await db.Products
            .AsNoTracking()
            .Where(p => p.TenantId == "tenant-alpha")
            .Keyset(new CursorPaginationParameters { First = 5, After = page1.EndCursor }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Descending(p => p.Price)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();

        var backToPage1 = await db.Products
            .AsNoTracking()
            .Where(p => p.TenantId == "tenant-alpha")
            .Keyset(new CursorPaginationParameters { Last = 5, Before = page2.StartCursor }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Descending(p => p.Price)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();

        if (backToPage1[0].Id != page1[0].Id)
        {
            throw new InvalidOperationException("Backward cursor navigation did not return to page 1.");
        }

        // 2. Projected keyset query + IPagedListExtensions (Map / LazyMap)
        var projectedCursor = await db.Products
            .AsNoTracking()
            .Keyset(new CursorPaginationParameters { First = 4 }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync(p => new ShowcaseProductDto(p.Id, p.TenantId, p.Name, p.Category, p.Price, p.IsActive, p.CreatedAt));

        ICursorPagedList<string> mappedNames = projectedCursor.Map(dto => dto.Name);

        var offsetPage = await db.Products
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .ToPagedListAsync(new PaginationParameters(1, 5));

        IPagedList<string> lazyMapped = offsetPage.LazyMap(p => p.Name);
        ICountedPagedList<ShowcaseProduct> countedInterface = CountedPagedList<ShowcaseProduct>.WithCount(offsetPage.ToList(), new PaginationParameters(1, 5), offsetPage.TotalCount ?? 5);
        ICountedPagedList<string> lazyCountedMapped = countedInterface.LazyMap(p => p.Name);
        ICountedPagedList<string> eagerCountedMapped = countedInterface.Map(p => p.Name);

        // 3. Direct CursorPagedList / CountedCursorPagedList & DefaultPagedListFactory
        var directCursor = CursorPagedList<int>.Create([1, 2, 3], "s1", "e1", false, true);
        var mappedDirect = directCursor.Map(x => x * 10);
        var countedCursor = new CountedCursorPagedList<int>([1, 2, 3], 30, "s1", "e1", false, true);
        var mappedCountedCursor = countedCursor.Map(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var factory = DefaultPagedListFactory.Instance;
        var emptyOffset = PagedList<int>.Empty(PaginationParameters.Default);

        PagedList<int> uncountedOffset = PagedList<int>.WithoutCount(
            [10, 20, 30],
            new PaginationParameters(2, 3),
            hasNextPage: true,
            hasPreviousPage: true);

        if (uncountedOffset.TotalCount is not null || uncountedOffset.TotalPages is not null ||
            uncountedOffset.Page != 2 || uncountedOffset.PageSize != 3 ||
            !uncountedOffset.HasNextPage || !uncountedOffset.HasPreviousPage || uncountedOffset.Count != 3)
        {
            throw new InvalidOperationException("PagedList<int>.WithoutCount invariant verification failed.");
        }

        IPagedListFactory pagedFactory = factory;
        IPagedList<int> factoryCountedOffset = pagedFactory.CreatePagedList<int>([1, 2, 3], totalCount: 25, page: 1, pageSize: 3, hasNextPage: null);
        IPagedList<int> factoryUncountedOffset = pagedFactory.CreatePagedList<int>([1, 2, 3], totalCount: null, page: 2, pageSize: 3, hasNextPage: false);

        if (factoryCountedOffset is not ICountedPagedList<int> || factoryCountedOffset.TotalCount != 25 || !factoryCountedOffset.HasNextPage ||
            factoryUncountedOffset.TotalCount is not null || !factoryUncountedOffset.HasPreviousPage || factoryUncountedOffset.HasNextPage)
        {
            throw new InvalidOperationException("IPagedListFactory.CreatePagedList invariant verification failed.");
        }

        ICursorPagedListFactory cursorFactory = factory;
        ICursorPagedList<int> factoryCountedCursor = cursorFactory.CreateCursorPagedList<int>(
            [1, 2, 3],
            totalCount: 30,
            startCursor: "s1",
            endCursor: "e1",
            hasPreviousPage: false,
            hasNextPage: true);
        ICursorPagedList<int> factoryUncountedCursor = cursorFactory.CreateCursorPagedList<int>(
            [4, 5],
            totalCount: null,
            startCursor: "s2",
            endCursor: "e2",
            hasPreviousPage: true,
            hasNextPage: false);

        if (factoryCountedCursor is not ICountedCursorPagedList<int> countedCursorFromFactory ||
            countedCursorFromFactory.TotalCount != 30 || factoryCountedCursor.HasPreviousPage || !factoryCountedCursor.HasNextPage ||
            factoryUncountedCursor is ICountedCursorPagedList<int> ||
            factoryUncountedCursor.StartCursor != "s2" || factoryUncountedCursor.EndCursor != "e2" ||
            !factoryUncountedCursor.HasPreviousPage || factoryUncountedCursor.HasNextPage)
        {
            throw new InvalidOperationException("ICursorPagedListFactory.CreateCursorPagedList invariant verification failed.");
        }

        if (mappedNames.Count != 4 || lazyMapped.Count != 5 || lazyCountedMapped.ExactTotalCount != 120 ||
            eagerCountedMapped.Count != 5 || mappedDirect[0] != 10 || mappedCountedCursor.TotalCount != 30 ||
            CursorPagedList<int>.Empty.Count != 0 || emptyOffset.Count != 0 || factory is null)
        {
            throw new InvalidOperationException("List materialization or projection check failed.");
        }

        Console.WriteLine($"  Tenant Keyset : page1[0]={page1[0].Id}, page2[0]={page2[0].Id}, back[0]={backToPage1[0].Id}");
        Console.WriteLine($"  Projections   : lazyCounted={lazyCountedMapped.ExactTotalCount}, countedCursorTotal={countedCursor.ExactTotalCount}");
    }
}
