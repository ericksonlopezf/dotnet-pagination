// Copyright © Erickson Lopez. MIT License.
using System;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Showcase.Support;

public sealed class ShowcaseDbContext : DbContext
{
    public ShowcaseDbContext(DbContextOptions<ShowcaseDbContext> options) : base(options)
    {
    }

    public DbSet<ShowcaseProduct> Products => Set<ShowcaseProduct>();

    public static ShowcaseDbContext CreateSeeded(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ShowcaseDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        var db = new ShowcaseDbContext(options);
        if (!db.Database.EnsureCreated())
        {
            return db;
        }

        string[] tenants = ["tenant-alpha", "tenant-beta", "tenant-gamma"];
        string[] categories = ["Electronics", "Books", "Home", "Cloud", "Hardware"];
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        for (int i = 1; i <= 120; i++)
        {
            db.Products.Add(new ShowcaseProduct
            {
                Id = i,
                TenantId = tenants[(i - 1) % tenants.Length],
                Name = $"Catalog Item {i:D3}",
                Category = categories[(i - 1) % categories.Length],
                Price = 10m + (i * 2.5m),
                IsActive = i % 5 != 0,
                CreatedAt = baseTime.AddMinutes(i * 15),
                Status = (ShowcaseProductStatus)(i % 3)
            });
        }

        db.SaveChanges();
        return db;
    }
}

public static class ShowcaseCryptoHelper
{
    public static byte[] CreateEphemeralKeyBytes() => RandomNumberGenerator.GetBytes(32);

    public static string CreateEphemeralKeyString() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
