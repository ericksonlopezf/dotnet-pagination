// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.Benchmarks.Database;

/// <summary>
/// Specifies the relational database engine target for pagination benchmarking.
/// </summary>
public enum DatabaseEngine
{
    /// <summary>Specifies the PostgreSQL database engine.</summary>
    PostgreSQL,
    /// <summary>Specifies the Microsoft SQL Server database engine.</summary>
    SQLServer,
    /// <summary>Specifies the MySQL database engine.</summary>
    MySQL,
    /// <summary>Specifies the Oracle database engine.</summary>
    Oracle,
    /// <summary>Specifies the SQLite embedded database engine.</summary>
    SQLite
}

/// <summary>
/// Provides factory methods for constructing connection strings and database options across supported benchmark database engines.
/// </summary>
public static class DbEngineFactory
{
    /// <summary>
    /// Retrieves the connection string for the specified database engine.
    /// </summary>
    /// <param name="engine">The target database engine.</param>
    /// <returns>The connection string configured for benchmark execution.</returns>
    public static string GetConnectionString(DatabaseEngine engine)
    {
        var sqliteDbPath = Path.Combine(Path.GetTempPath(), "pagination_benchmark.db");
        return engine switch
        {
            DatabaseEngine.PostgreSQL => "Host=localhost;Database=pagination_benchmark;Username=benchmark_user;Password=benchmark_password",
            DatabaseEngine.SQLServer => "Server=localhost,14330;Database=pagination_benchmark;User Id=sa;Password=Benchmark_password_123!;TrustServerCertificate=True",
            DatabaseEngine.MySQL => "Server=localhost;Database=pagination_benchmark;Uid=benchmark_user;Pwd=benchmark_password;",
            DatabaseEngine.Oracle => "Data Source=localhost:1521/FREEPDB1;User Id=benchmark_user;Password=benchmark_password;",
            DatabaseEngine.SQLite => $"Data Source={sqliteDbPath}",
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, null)
        };
    }

    /// <summary>
    /// Creates pre-configured database context options for benchmark executions.
    /// </summary>
    /// <param name="engine">The target database engine.</param>
    /// <returns>The configured <see cref="DbContextOptions{AppDbContext}"/> instance.</returns>
    public static DbContextOptions<AppDbContext> CreateOptions(DatabaseEngine engine)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        var connectionString = GetConnectionString(engine);

        switch (engine)
        {
            case DatabaseEngine.PostgreSQL:
                builder.UseNpgsql(connectionString);
                break;
            case DatabaseEngine.SQLServer:
                builder.UseSqlServer(connectionString);
                break;
            case DatabaseEngine.MySQL:
                builder.UseMySQL(connectionString);
                break;
            case DatabaseEngine.Oracle:
                builder.UseOracle(connectionString);
                break;
            case DatabaseEngine.SQLite:
                builder.UseSqlite(connectionString);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(engine), engine, null);
        }

        // Common settings for benchmarking: disable tracking for performance parity
        builder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        
        return builder.Options;
    }
}
