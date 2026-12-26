// Copyright © Erickson Lopez. MIT License.
using DemoApp.Domain;
using Microsoft.EntityFrameworkCore;

namespace DemoApp.Infrastructure;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<Product> Products => Set<Product>();
}

