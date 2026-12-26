// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Xunit;

namespace EricksonLopez.Pagination.EntityFrameworkCore.Tests;

public sealed class MutationKillingEfCoreRound2Tests
{
    private sealed class DeepL1 { [Filterable] public DeepL2 N2 { get; set; } = new(); }
    private sealed class DeepL2 { [Filterable] public DeepL3 N3 { get; set; } = new(); }
    private sealed class DeepL3 { [Filterable] public int Val { get; set; } }

    private sealed class Round2Entity
    {
        [Filterable] public int Id { get; set; }
        [Filterable] public long LongId { get; set; }
        [Filterable] public string Code { get; set; } = string.Empty;
        public int? NullableScore { get; set; }
        public TestState EnumVal { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTimeOffset CreatedOffset { get; set; }
        public Guid GuidKey { get; set; }
        public bool BoolFlag { get; set; }
        [Filterable] public NestedInfo Nested { get; set; } = new();
        [Filterable] public DeepL1 N1 { get; set; } = new();
    }

    private sealed class SchemaEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class NestedInfo
    {
        [Filterable] public int SubId { get; set; }
    }

    private sealed class CompositePkOrderEntity
    {
        public int Bucket { get; set; }
        public int Seq { get; set; }
        public int Rank { get; set; }
    }

    private sealed class CompositeShadowOrderEntity
    {
        public int Rank { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class SixteenShadowPkEntity
    {
        public int Rank { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class EmptyModelDbContext : DbContext
    {
        public EmptyModelDbContext(DbContextOptions<EmptyModelDbContext> options) : base(options) { }
    }

    private sealed class SixteenStringRow
    {
        public string? S1 { get; set; }
        public string? S2 { get; set; }
        public string? S3 { get; set; }
        public string? S4 { get; set; }
        public string? S5 { get; set; }
        public string? S6 { get; set; }
        public string? S7 { get; set; }
        public string? S8 { get; set; }
        public string? S9 { get; set; }
        public string? S10 { get; set; }
        public string? S11 { get; set; }
        public string? S12 { get; set; }
        public string? S13 { get; set; }
        public string? S14 { get; set; }
        public string? S15 { get; set; }
        public string? S16 { get; set; }
    }

    private sealed class SixteenPkEntity
    {
        public int K1 { get; set; }
        public int K2 { get; set; }
        public int K3 { get; set; }
        public int K4 { get; set; }
        public int K5 { get; set; }
        public int K6 { get; set; }
        public int K7 { get; set; }
        public int K8 { get; set; }
        public int K9 { get; set; }
        public int K10 { get; set; }
        public int K11 { get; set; }
        public int K12 { get; set; }
        public int K13 { get; set; }
        public int K14 { get; set; }
        public int K15 { get; set; }
        public int K16 { get; set; }
    }

    private sealed class SeventeenPkEntity
    {
        public int K1 { get; set; }
        public int K2 { get; set; }
        public int K3 { get; set; }
        public int K4 { get; set; }
        public int K5 { get; set; }
        public int K6 { get; set; }
        public int K7 { get; set; }
        public int K8 { get; set; }
        public int K9 { get; set; }
        public int K10 { get; set; }
        public int K11 { get; set; }
        public int K12 { get; set; }
        public int K13 { get; set; }
        public int K14 { get; set; }
        public int K15 { get; set; }
        public int K16 { get; set; }
        public int K17 { get; set; }
    }

    private sealed class CommandCountingInterceptor : DbCommandInterceptor
    {
        public int CommandCount { get; set; }
        public List<object?> LastParameterValues { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            CommandCount++;
            CaptureParams(command);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            CommandCount++;
            CaptureParams(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void CaptureParams(DbCommand command)
        {
            LastParameterValues.Clear();
            foreach (DbParameter p in command.Parameters)
            {
                LastParameterValues.Add(p.Value);
            }
        }
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);
        public void Dispose() { }

        private sealed class CapturingLogger : ILogger
        {
            private readonly List<(LogLevel Level, string Message)> _entries;
            public CapturingLogger(List<(LogLevel Level, string Message)> entries) => _entries = entries;
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => _entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private sealed class Round2DbContext : DbContext
    {
        public Round2DbContext(DbContextOptions<Round2DbContext> options) : base(options) { }

        public DbSet<Round2Entity> Entities => Set<Round2Entity>();
        public DbSet<SchemaEntity> SchemaEntities => Set<SchemaEntity>();
        public DbSet<CompositePkOrderEntity> CompositePks => Set<CompositePkOrderEntity>();
        public DbSet<CompositeShadowOrderEntity> ShadowComposites => Set<CompositeShadowOrderEntity>();
        public DbSet<SixteenShadowPkEntity> SixteenShadowPks => Set<SixteenShadowPkEntity>();
        public DbSet<SixteenPkEntity> SixteenPks => Set<SixteenPkEntity>();
        public DbSet<SeventeenPkEntity> SeventeenPks => Set<SeventeenPkEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Round2Entity>().OwnsOne(e => e.Nested);
            modelBuilder.Entity<Round2Entity>().OwnsOne(e => e.N1, b1 => b1.OwnsOne(x => x.N2, b2 => b2.OwnsOne(x => x.N3)));
            modelBuilder.Entity<SchemaEntity>().ToTable("SchemaRows");
            modelBuilder.Entity<CompositePkOrderEntity>().HasKey(e => new { e.Bucket, e.Seq });
            modelBuilder.Entity<CompositeShadowOrderEntity>().Property<int>("ShadowBucket");
            modelBuilder.Entity<CompositeShadowOrderEntity>().Property<int>("ShadowSeq");
            modelBuilder.Entity<CompositeShadowOrderEntity>().HasKey("ShadowBucket", "ShadowSeq");
            var s16 = modelBuilder.Entity<SixteenShadowPkEntity>();
            var s16Names = new string[16];
            for (int i = 0; i < 16; i++)
            {
                s16Names[i] = $"S{i + 1}";
                s16.Property<int>(s16Names[i]);
            }
            s16.HasKey(s16Names);
            modelBuilder.Entity<SixteenPkEntity>().HasKey(e => new
            {
                e.K1,
                e.K2,
                e.K3,
                e.K4,
                e.K5,
                e.K6,
                e.K7,
                e.K8,
                e.K9,
                e.K10,
                e.K11,
                e.K12,
                e.K13,
                e.K14,
                e.K15,
                e.K16
            });
            modelBuilder.Entity<SeventeenPkEntity>().HasKey(e => new
            {
                e.K1,
                e.K2,
                e.K3,
                e.K4,
                e.K5,
                e.K6,
                e.K7,
                e.K8,
                e.K9,
                e.K10,
                e.K11,
                e.K12,
                e.K13,
                e.K14,
                e.K15,
                e.K16,
                e.K17
            });
        }
    }

    private sealed class PassThroughEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => opaqueCursor;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(opaqueCursor);
    }

    private sealed class ExpandingEncoder : ICursorEncoder
    {
        private readonly int _decodedLength;
        public ExpandingEncoder(int decodedLength) => _decodedLength = decodedLength;
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => new string('x', _decodedLength);
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(new string('x', _decodedLength));
    }

    private readonly struct ValueStructRow
    {
        public int Id { get; init; }
    }

    private sealed class FakeAsyncValueProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public FakeAsyncValueProvider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(Expression expression) => new FakeAsyncValueQueryable<T>(_inner.Provider.CreateQuery<T>(expression), this);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new FakeAsyncValueQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression), new FakeAsyncValueProvider<TElement>(_inner.Provider.CreateQuery<TElement>(expression)));
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeAsyncValueQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public FakeAsyncValueQueryable(IQueryable<T> inner, IQueryProvider? provider = null)
        {
            _inner = inner;
            Provider = provider ?? new FakeAsyncValueProvider<T>(inner);
        }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (var item in _inner) yield return item;
            await Task.CompletedTask;
        }
    }

    private sealed class CapturingWhereProvider<T> : IQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public List<Expression> WhereExpressions { get; } = new();
        public CapturingWhereProvider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(Expression expression) => new CapturingWhereQueryable<T>(_inner.Provider.CreateQuery<T>(expression), this);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            if (expression is MethodCallExpression m && m.Method.Name == nameof(Queryable.Where))
                WhereExpressions.Add(expression);
            return new CapturingWhereQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression), this);
        }
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
    }

    private sealed class CapturingWhereQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public CapturingWhereQueryable(IQueryable<T> inner, IQueryProvider provider) { _inner = inner; Provider = provider; }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (var item in _inner) yield return item;
            await Task.CompletedTask;
        }
    }

    private static IQueryable<T> AsAsyncQueryable<T>(IEnumerable<T> source)
    {
        var inner = source.AsQueryable();
        return new CapturingWhereQueryable<T>(inner, new CapturingWhereProvider<T>(inner));
    }

    private sealed class ProviderAwareQueryProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public ProviderAwareQueryProvider(IQueryable<T> inner, IServiceProvider sp) { _inner = inner; Instance = sp; }
        public IServiceProvider Instance { get; }
        public IQueryable CreateQuery(Expression expression) => _inner.Provider.CreateQuery(expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => _inner.Provider.CreateQuery<TElement>(expression);
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => ((Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)_inner.Provider).ExecuteAsync<TResult>(expression, cancellationToken);
    }

    private sealed class ProviderAwareQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public ProviderAwareQueryable(IQueryable<T> inner, IServiceProvider sp)
        {
            _inner = inner;
            Provider = new ProviderAwareQueryProvider<T>(inner, sp);
        }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class DbContextAwareQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public DbContextAwareQueryable(IQueryable<T> inner, IServiceProvider sp)
        {
            _inner = inner;
            Instance = sp;
        }
        public IServiceProvider Instance { get; }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider => _inner.Provider;
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private static async Task<(SqliteConnection Conn, Round2DbContext Ctx, CommandCountingInterceptor Interceptor, CapturingLoggerFactory Logger)> CreateCtxAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var interceptor = new CommandCountingInterceptor();
        var logger = new CapturingLoggerFactory();
        var opts = new DbContextOptionsBuilder<Round2DbContext>()
            .UseSqlite(conn)
            .AddInterceptors(interceptor)
            .UseLoggerFactory(logger)
            .Options;
        var ctx = new Round2DbContext(opts);
        await ctx.Database.EnsureCreatedAsync();
        return (conn, ctx, interceptor, logger);
    }

    // 1. KeysetBuilder 16-Column Projection Slots & 1..15 Bounds

    [Fact]
    public async Task KeysetBuilder_Projected16Strings_Escaping_Nulls_And_1To15Columns_KillMutants()
    {
        var enc = new PassThroughEncoder();
        var data = AsAsyncQueryable(new[]
        {
            new SixteenStringRow
            {
                S1 = "1%a|1", S2 = "2%b|2", S3 = "3%c|3", S4 = "4%d|4",
                S5 = "5%e|5", S6 = "6%f|6", S7 = "7%g|7", S8 = "8%h|8",
                S9 = "9%i|9", S10 = "10%j|10", S11 = "11%k|11", S12 = "12%l|12",
                S13 = "13%m|13", S14 = "14%n|14", S15 = "15%o|15", S16 = "16%p|16"
            },
            new SixteenStringRow
            {
                S1 = null, S2 = null, S3 = null, S4 = null,
                S5 = null, S6 = null, S7 = null, S8 = null,
                S9 = null, S10 = null, S11 = null, S12 = null,
                S13 = null, S14 = null, S15 = null, S16 = null
            }
        });

        var page16 = await data.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: enc)
            .Descending(x => x.S1!).Descending(x => x.S2!).Descending(x => x.S3!).Descending(x => x.S4!)
            .Descending(x => x.S5!).Descending(x => x.S6!).Descending(x => x.S7!).Descending(x => x.S8!)
            .Descending(x => x.S9!).Descending(x => x.S10!).Descending(x => x.S11!).Descending(x => x.S12!)
            .Descending(x => x.S13!).Descending(x => x.S14!).Descending(x => x.S15!).Descending(x => x.S16!)
            .ToCursorPagedListAsync(x => x.S1);

        var startParts = page16.StartCursor!.Split('|');
        startParts.Should().HaveCount(19);
        for (int i = 0; i < 16; i++)
        {
            startParts[3 + i].Should().Contain("%25").And.Contain("%7C");
        }

        var endParts = page16.EndCursor!.Split('|');
        endParts.Should().HaveCount(19);
        for (int i = 0; i < 16; i++)
        {
            endParts[3 + i].Should().Be(string.Empty);
        }

        var selectors = new Expression<Func<SixteenStringRow, string>>[]
        {
            x => x.S1!, x => x.S2!, x => x.S3!, x => x.S4!,
            x => x.S5!, x => x.S6!, x => x.S7!, x => x.S8!,
            x => x.S9!, x => x.S10!, x => x.S11!, x => x.S12!,
            x => x.S13!, x => x.S14!, x => x.S15!, x => x.S16!
        };

        for (int k = 1; k <= 15; k++)
        {
            var builder = data.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc);
            for (int c = 0; c < k; c++) builder = builder.Descending(selectors[c]);
            var res = await builder.ToCursorPagedListAsync(x => x.S1);
            res.StartCursor!.Split('|').Should().HaveCount(3 + k);
        }
    }

    // 2. KeysetBuilder Null Guards, Streaming, Fingerprints, Enum, Guid

    [Fact]
    public async Task KeysetBuilder_Guards_StreamingMaterialize_Fingerprint_And_Legacy_KillMutants()
    {
        var (conn, ctx, interceptor, _) = await CreateCtxAsync();
        await using var _ = conn;
        await using var __ = ctx;

        for (int i = 1; i <= 3; i++)
        {
            ctx.Entities.Add(new Round2Entity
            {
                Id = i,
                LongId = i * 10L,
                Code = i == 1 ? "10%A" : i == 2 ? "20%B" : "30%C",
                NullableScore = i,
                EnumVal = i <= 2 ? TestState.One : TestState.Two,
                CreatedAt = new DateTime(2026, 3, i, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, i, 10, 0, 0, TimeSpan.Zero),
                GuidKey = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}")
            });
        }
        await ctx.SaveChangesAsync();

        // Null guards & non-member nullable selector "Property"
        Action nullAsc = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending<int>(null!);
        Action nullDesc = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Descending<int>(null!);
        nullAsc.Should().Throw<ArgumentNullException>();
        nullDesc.Should().Throw<ArgumentNullException>();

        Action nonMemAsc = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => (int?)x.Id);
        Action nonMemDesc = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Descending(x => (int?)x.Id);
        nonMemAsc.Should().Throw<InvalidOperationException>().WithMessage("*'Property'*");
        nonMemDesc.Should().Throw<InvalidOperationException>().WithMessage("*'Property'*");

        Action nullablePropDesc = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Descending("NullableScore");
        nullablePropDesc.Should().Throw<InvalidOperationException>();

        // First = 2 (Before == null) AND empty CursorPaginationParameters() across all 3 methods (kills Before != "")
        var fwdNonProj = await ctx.Entities.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.Id).ToCursorPagedListAsync();
        fwdNonProj.Select(x => x.Id).Should().Equal(1, 2);
        var defaultNonProj = await ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToCursorPagedListAsync();
        defaultNonProj.Select(x => x.Id).Should().Equal(1, 2, 3);
        var fwdProj = await ctx.Entities.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        fwdProj.Should().Equal(1, 2);
        var defaultProj = await ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        defaultProj.Should().Equal(1, 2, 3);
        var fwdStream = new List<int>();
        await foreach (var e in ctx.Entities.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.Id).ToPagedAsyncEnumerable())
            fwdStream.Add(e.Id);
        fwdStream.Should().Equal(1);
        interceptor.LastParameterValues.Should().Contain(2); // takeCount = pageSize + 1 = 2 (kills true ? int.MaxValue)
        var defaultStream = new List<int>();
        await foreach (var e in ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToPagedAsyncEnumerable())
            defaultStream.Add(e.Id);
        defaultStream.Should().Equal(1, 2, 3);

        // defaultPageSize: int.MaxValue across all 3 methods
        var mem = AsAsyncQueryable(ctx.Entities.ToList());
        (await mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToCursorPagedListAsync()).Should().HaveCount(3);
        (await mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id)).Should().HaveCount(3);
        var maxStream = new List<int>();
        await foreach (var e in mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToPagedAsyncEnumerable())
            maxStream.Add(e.Id);
        maxStream.Should().Equal(1, 2, 3);

        // ToStreamingAsyncEnumerable chunkSize <= 0 message
        Action badChunk = () => ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 0);
        badChunk.Should().Throw<ArgumentOutOfRangeException>().WithMessage("Chunk size must be greater than zero.*");

        // ToStreamingAsyncEnumerable uses materializeChunk: false (cancelling on item 1 stops BEFORE item 2!)
        using var ctsStream = new CancellationTokenSource();
        var yieldedBeforeCancel = new List<int>();
        Func<Task> cancelMidChunk = async () =>
        {
            await foreach (var item in ctx.Entities.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 10, cancellationToken: ctsStream.Token))
            {
                yieldedBeforeCancel.Add(item.Id);
                ctsStream.Cancel();
            }
        };
        await cancelMidChunk.Should().ThrowAsync<OperationCanceledException>();
        yieldedBeforeCancel.Should().Equal(1);

        // ApplyNoTrackingIfSupported: struct + FakeAsyncValueProvider -> throws if || instead of &&
        var structQuery = new FakeAsyncValueQueryable<ValueStructRow>(new[] { new ValueStructRow { Id = 1 } }.AsQueryable());
        var structItems = new List<int>();
        await foreach (var item in structQuery.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 2))
            structItems.Add(item.Id);
        structItems.Should().Equal(1);

        // Fingerprint exact FNV-1a verification
        var enc = new PassThroughEncoder();
        var fpAsc = mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpExpr = mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id + 0).GetKeysetSchemaFingerprint();
        var fpTenA = mem.Keyset(new CursorPaginationParameters()).WithTenant("alpha").Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpTenB = mem.Keyset(new CursorPaginationParameters()).WithTenant("bravo").Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        fpAsc.Should().NotBe(fpExpr);
        fpTenA.Should().NotBe(fpTenB);

        uint expectedHash = 2166136261u;
        const uint prime = 16777619u;
        foreach (char c in typeof(Round2Entity).ToString()) { expectedHash ^= (byte)c; expectedHash *= prime; }
        foreach (char c in "Id") { expectedHash ^= (byte)c; expectedHash *= prime; }
        foreach (char c in typeof(int).ToString()) { expectedHash ^= (byte)c; expectedHash *= prime; }
        expectedHash ^= 0x01;
        expectedHash *= prime;
        fpAsc.Should().Be(expectedHash.ToString("X8", CultureInfo.InvariantCulture));

        // Exact FNV-1a for WithTenant("alpha") (kills |= in _tenantId loop) and non-MemberExpression x => x.Id + 0 (kills "Stryker was here!")
        uint tenHash = 2166136261u;
        foreach (char c in "alpha") { tenHash ^= (byte)c; tenHash *= prime; }
        foreach (char c in typeof(Round2Entity).ToString()) { tenHash ^= (byte)c; tenHash *= prime; }
        foreach (char c in "Id") { tenHash ^= (byte)c; tenHash *= prime; }
        foreach (char c in typeof(int).ToString()) { tenHash ^= (byte)c; tenHash *= prime; }
        tenHash ^= 0x01;
        tenHash *= prime;
        fpTenA.Should().Be(tenHash.ToString("X8", CultureInfo.InvariantCulture));

        uint exprHash = 2166136261u;
        foreach (char c in typeof(Round2Entity).ToString()) { exprHash ^= (byte)c; exprHash *= prime; }
        foreach (char c in typeof(int).ToString()) { exprHash ^= (byte)c; exprHash *= prime; }
        exprHash ^= 0x01;
        exprHash *= prime;
        fpExpr.Should().Be(exprHash.ToString("X8", CultureInfo.InvariantCulture));

        // Before == "" must be treated as forward ASC (not backward DESC) across all 3 methods (kills Before != "")
        var emptyBefore1 = await ctx.Entities.Keyset(new CursorPaginationParameters { Before = "" }, defaultPageSize: 2).Ascending(x => x.Id).ToCursorPagedListAsync();
        emptyBefore1.Select(x => x.Id).Should().Equal(1, 2);
        emptyBefore1.HasNextPage.Should().BeTrue();
        var emptyBefore2 = await ctx.Entities.Keyset(new CursorPaginationParameters { Before = "" }, defaultPageSize: 2).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        emptyBefore2.Should().Equal(1, 2);
        var emptyBefore3 = new List<int>();
        await foreach (var e in ctx.Entities.Keyset(new CursorPaginationParameters { Before = "" }).Ascending(x => x.Id).ToPagedAsyncEnumerable())
            emptyBefore3.Add(e.Id);
        emptyBefore3.Should().Equal(1, 2, 3);

        // Percent & Pipe escaping and %25 unescaping round-trip ("10%Z" < "10Y" in Ordinal/SQLite, whereas "10Z" > "10Y")
        var pctPipeMem = AsAsyncQueryable(new[]
        {
            new Round2Entity { Id = 1, Code = "10%Z|1" },
            new Round2Entity { Id = 2, Code = "10Y|2" }
        });
        var pctPipe1 = await pctPipeMem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPipe1.EndCursor.Should().EndWith("|10%25Z%7C1");
        var pctPipe2 = await pctPipeMem.Keyset(new CursorPaginationParameters { First = 1, After = pctPipe1.EndCursor }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPipe2.Should().ContainSingle(x => x.Id == 2);

        // Percent escaping & unescaping + DateTime/DateTimeOffset "O" + null string -> ""
        var pctPage1 = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPage1.EndCursor.Should().EndWith("|10%25A");
        var pctPage2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = pctPage1.EndCursor }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPage2.Should().ContainSingle(x => x.Id == 2);

        var dtPage = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.CreatedAt).ToCursorPagedListAsync();
        dtPage.StartCursor.Should().Contain("2026-03-01T10:00:00.0000000Z");
        var dtoPage = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.CreatedOffset).ToCursorPagedListAsync();
        dtoPage.StartCursor.Should().Contain("2026-03-01T10:00:00.0000000+00:00");

        var nullStrPage = await AsAsyncQueryable(new[] { new SixteenStringRow { S1 = null } })
            .Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.S1!).ToCursorPagedListAsync();
        nullStrPage.StartCursor.Should().EndWith("|");

        // Decoded length boundary 4096 vs 4097
        Func<Task> len4096 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = new string('a', 4096) }, cursorEncoder: enc, acceptLegacyCursors: true).Ascending(x => x.Code).ToCursorPagedListAsync();
        await len4096.Should().NotThrowAsync();
        Func<Task> len4097 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "x" }, cursorEncoder: new ExpandingEncoder(4097)).Ascending(x => x.Code).ToCursorPagedListAsync();
        await len4097.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Decoded cursor exceeds maximum allowed length of 4096 characters.*");

        // Tenant v1 & legacy v1 messages + Logger/MeterListener
        Func<Task> tenantV1 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc).WithTenant("t1").Ascending(x => x.Id).ToCursorPagedListAsync();
        await tenantV1.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy v1 cursor format is unconditionally forbidden when tenant isolation (WithTenant) is active.*");

        Func<Task> rejectV1 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc, acceptLegacyCursors: false).Ascending(x => x.Id).ToCursorPagedListAsync();
        await rejectV1.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true in PaginationCoreOptions to re-enable, or let all active v1 cursors expire before setting it to false.*");

        long legacyMetricCount = 0;
        var logFactory = new CapturingLoggerFactory();
        var prevLogger = PaginationDiagnostics.LoggerFactory;
        PaginationDiagnostics.LoggerFactory = logFactory;
        try
        {
            using var listener = new MeterListener();
            listener.InstrumentPublished = (instrument, ml) =>
            {
                if (instrument.Meter.Name == "EricksonLopez.Pagination" && instrument.Name == "pagination.legacy_cursor_accepted")
                    ml.EnableMeasurementEvents(instrument);
            };
            listener.SetMeasurementEventCallback<long>((_, m, _, _) => legacyMetricCount += m);
            listener.Start();

            var legacyOk = await mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc, acceptLegacyCursors: true)
                .Ascending(x => x.Id).ToCursorPagedListAsync();
            legacyOk.Should().ContainSingle(x => x.Id == 2);
        }
        finally
        {
            PaginationDiagnostics.LoggerFactory = prevLogger;
        }
        legacyMetricCount.Should().BeGreaterThanOrEqualTo(1);
        logFactory.Entries.Should().Contain(e => e.Message.Contains("A legacy v1 keyset cursor was successfully parsed") && e.Message.Contains("or let all active v1 cursors expire before setting it to false."));

        // Enum primary keyset + Guid descending forward (wantLessThan = true CompareTo)
        var enumFwd1 = await mem.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        var enumFwd2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = enumFwd1.EndCursor }).Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        enumFwd2.Should().ContainSingle(x => x.Id == 3);

        var guidDesc1 = await mem.Keyset(new CursorPaginationParameters { First = 1 }).Descending(x => x.GuidKey).Ascending(x => x.Id).ToCursorPagedListAsync();
        var guidDesc2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = guidDesc1.EndCursor }).Descending(x => x.GuidKey).Ascending(x => x.Id).ToCursorPagedListAsync();
        guidDesc2.Should().ContainSingle(x => x.Id == 2);

        // BuildCompositePredicate single-column vs multi-column verification + Guid LessThanOrEqual bounding check
        var capProvider = new CapturingWhereProvider<Round2Entity>(mem);
        var capQuery = new CapturingWhereQueryable<Round2Entity>(mem, capProvider);
        await capQuery.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpAsc}|1" }, cursorEncoder: enc)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        var singleLambda = ((UnaryExpression)((MethodCallExpression)capProvider.WhereExpressions[0]).Arguments[1]).Operand as LambdaExpression;
        singleLambda!.Body.NodeType.Should().Be(ExpressionType.GreaterThan);

        capProvider.WhereExpressions.Clear();
        var fpGuidDesc = mem.Keyset(new CursorPaginationParameters()).Descending(x => x.GuidKey).Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        await capQuery.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpGuidDesc}|33333333-3333-3333-3333-333333333333|3" }, cursorEncoder: enc)
            .Descending(x => x.GuidKey).Ascending(x => x.Id).ToCursorPagedListAsync();
        var multiLambda = ((UnaryExpression)((MethodCallExpression)capProvider.WhereExpressions[0]).Arguments[1]).Operand as LambdaExpression;
        var multiAndAlso = multiLambda!.Body.Should().BeAssignableTo<BinaryExpression>().Which;
        multiAndAlso.NodeType.Should().Be(ExpressionType.AndAlso);
        multiAndAlso.Left.NodeType.Should().Be(ExpressionType.LessThanOrEqual);

        // Bool (no < / <= operators in Expression) hits CompareTo fallback in BuildComparisonOrEqual with lessThan = true (L941)!
        var boolMem = AsAsyncQueryable(new[]
        {
            new Round2Entity { Id = 1, BoolFlag = false },
            new Round2Entity { Id = 2, BoolFlag = true }
        });
        var boolCap = new CapturingWhereProvider<Round2Entity>(boolMem);
        var boolQuery = new CapturingWhereQueryable<Round2Entity>(boolMem, boolCap);
        var fpBool = boolMem.Keyset(new CursorPaginationParameters()).Descending(x => x.BoolFlag).Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        await boolQuery.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpBool}|True|2" }, cursorEncoder: enc)
            .Descending(x => x.BoolFlag).Ascending(x => x.Id).ToCursorPagedListAsync();
        var boolLambda = ((UnaryExpression)((MethodCallExpression)boolCap.WhereExpressions[0]).Arguments[1]).Operand as LambdaExpression;
        var boolAndAlso = boolLambda!.Body.Should().BeAssignableTo<BinaryExpression>().Which;
        boolAndAlso.Left.NodeType.Should().Be(ExpressionType.LessThanOrEqual);
    }

    // 3. Dialect Extensions (wasClosed, Open/Close, Param Values)

    private sealed class DialectSpyCommand : DbCommand
    {
        private readonly DialectSpyConnection _conn;
        private readonly DialectSpyParamCollection _params = new();
        public DialectSpyCommand(DialectSpyConnection conn) => _conn = conn;
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get; set; } = string.Empty;
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get => _conn; set { } }
        protected override DbParameterCollection DbParameterCollection => _params;
        protected override DbTransaction? DbTransaction { get; set; }
        public override void Cancel() { }
        public override int ExecuteNonQuery() => 0;
        public override object? ExecuteScalar() => 42L;
        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            if (_conn.State != ConnectionState.Open)
                throw new InvalidOperationException("Connection must be open before ExecuteScalarAsync.");
            _conn.CapturedParameters.Clear();
            foreach (DialectSpyParameter p in _params)
                _conn.CapturedParameters[p.ParameterName] = p.Value;
            if (_conn.ExceptionToThrow != null) throw _conn.ExceptionToThrow;
            return Task.FromResult(_conn.ScalarResult);
        }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new DialectSpyParameter();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
    }

    private sealed class DialectSpyParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ParameterName { get; set; } = string.Empty;
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;
        public override object? Value { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override int Size { get; set; }
        public override void ResetDbType() { }
    }

    private sealed class DialectSpyParamCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = new();
        public override int Count => _items.Count;
        public override object SyncRoot => _items;
        public override int Add(object value) { _items.Add((DbParameter)value); return _items.Count - 1; }
        public override void AddRange(Array values) { foreach (var v in values) Add(v); }
        public override void Clear() => _items.Clear();
        public override bool Contains(object value) => _items.Contains((DbParameter)value);
        public override bool Contains(string value) => _items.Any(p => p.ParameterName == value);
        public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_items).CopyTo(array, index);
        public override System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _items.RemoveAt(index);
        public override void RemoveAt(string parameterName) => _items.RemoveAll(p => p.ParameterName == parameterName);
        protected override DbParameter GetParameter(int index) => _items[index];
        protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
        protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
    }

    private sealed class DialectSpyConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        public int OpenCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public object? ScalarResult { get; set; } = 42L;
        public Exception? ExceptionToThrow { get; set; }
        public Dictionary<string, object?> CapturedParameters { get; } = new(StringComparer.Ordinal);
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => "Spy";
        public override string DataSource => "Spy";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Open() { OpenCalls++; _state = ConnectionState.Open; }
        public override Task OpenAsync(CancellationToken cancellationToken) { Open(); return Task.CompletedTask; }
        public override void Close() { CloseCalls++; _state = ConnectionState.Closed; }
        public override Task CloseAsync() { Close(); return Task.CompletedTask; }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => new DialectSpyCommand(this);
    }

    private sealed class SpyApproxDbContext<TProvider> : DbContext where TProvider : class, IDatabaseProvider
    {
        private readonly DbConnection _conn;
        private readonly ILoggerFactory? _loggerFactory;

        public SpyApproxDbContext(DbConnection conn, ILoggerFactory? loggerFactory = null)
        {
            _conn = conn;
            _loggerFactory = loggerFactory;
        }

        public DbSet<Round2Entity> Entities => Set<Round2Entity>();
        public DbSet<SchemaEntity> SchemaEntities => Set<SchemaEntity>();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlite(_conn);
            if (typeof(TProvider) != typeof(NoReplaceProvider))
            {
                optionsBuilder.ReplaceService<IDatabaseProvider, TProvider>();
            }
            if (_loggerFactory != null) optionsBuilder.UseLoggerFactory(_loggerFactory);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Round2Entity>().OwnsOne(e => e.Nested);
            modelBuilder.Entity<Round2Entity>().OwnsOne(e => e.N1, b1 => b1.OwnsOne(x => x.N2, b2 => b2.OwnsOne(x => x.N3)));
            modelBuilder.Entity<SchemaEntity>().ToTable("SchemaRows", typeof(TProvider) == typeof(FakeNpgsqlProvider) ? "custom_pg" : "custom_sql");
        }
    }

    private sealed class NoReplaceProvider : IDatabaseProvider
    {
        public string Name => "None";
        public bool IsConfigured(IDbContextOptions options) => true;
    }

    private sealed class FakeNpgsqlProvider : IDatabaseProvider
    {
        public string Name => "Npgsql.EntityFrameworkCore.PostgreSQL";
        public bool IsConfigured(IDbContextOptions options) => true;
    }

    private sealed class FakeSqlServerProvider : IDatabaseProvider
    {
        public string Name => "Microsoft.EntityFrameworkCore.SqlServer";
        public bool IsConfigured(IDbContextOptions options) => true;
    }

    [Fact]
    public async Task DialectApproximateCounts_OpenCloseStateTransitions_And_ParameterVerification_KillMutants()
    {
        // PostgreSql: closed -> opens & closes + verifies @tableName/@schemaName; already open -> stays open
        var pgSpy = new DialectSpyConnection();
        await using (var pgCtx = new SpyApproxDbContext<NoReplaceProvider>(pgSpy))
        {
            var c1 = await pgCtx.GetApproximateCountAsync("Orders", "sales");
            c1.Should().Be(42L);
            pgSpy.OpenCalls.Should().Be(1);
            pgSpy.CloseCalls.Should().Be(1);
            pgSpy.State.Should().Be(ConnectionState.Closed);
            pgSpy.CapturedParameters["@tableName"].Should().Be("Orders");
            pgSpy.CapturedParameters["@schemaName"].Should().Be("sales");

            pgSpy.Open();
            var c2 = await pgCtx.GetApproximateCountAsync("Orders", "sales");
            c2.Should().Be(42L);
            pgSpy.OpenCalls.Should().Be(2);
            pgSpy.CloseCalls.Should().Be(1); // MUST NOT close already-open connection
            pgSpy.State.Should().Be(ConnectionState.Open);
        }

        // SqlServer: closed -> opens & closes + verifies @tableName/@schemaName; already open -> stays open
        var sqlSpy = new DialectSpyConnection();
        await using (var sqlCtx = new SpyApproxDbContext<NoReplaceProvider>(sqlSpy))
        {
            var c1 = await sqlCtx.GetSqlServerApproximateCountAsync("Orders", "dbo");
            c1.Should().Be(42L);
            sqlSpy.OpenCalls.Should().Be(1);
            sqlSpy.CloseCalls.Should().Be(1);
            sqlSpy.CapturedParameters["@tableName"].Should().Be("Orders");
            sqlSpy.CapturedParameters["@schemaName"].Should().Be("dbo");

            sqlSpy.Open();
            var c2 = await sqlCtx.GetSqlServerApproximateCountAsync("Orders", "dbo");
            c2.Should().Be(42L);
            sqlSpy.CloseCalls.Should().Be(1);
        }

        // Oracle: closed -> opens & closes; already open -> stays open
        var oraSpy = new DialectSpyConnection();
        await using (var oraCtx = new SpyApproxDbContext<NoReplaceProvider>(oraSpy))
        {
            var c1 = await oraCtx.GetOracleApproximateCountAsync("Orders", "HR");
            c1.Should().Be(42L);
            oraSpy.OpenCalls.Should().Be(1);
            oraSpy.CloseCalls.Should().Be(1);

            oraSpy.Open();
            var c2 = await oraCtx.GetOracleApproximateCountAsync("Orders", "HR");
            c2.Should().Be(42L);
            oraSpy.CloseCalls.Should().Be(1);
        }

        // PostgreSql BuildRowValuePredicate exact empty-columns message
        Action emptyCols = () => PostgreSqlPaginationExtensions.BuildRowValuePredicate([], [], false);
        emptyCols.Should().Throw<ArgumentException>().WithMessage("At least one column is required.*");
    }

    // 4. QueryableExtensions Offset, Activity, Filter, Logging & Approx

    [Fact]
    public async Task QueryableExtensions_Activity_FastEmpty_AdjustedCount_Batched_Sort_Filter_And_Logs_KillMutants()
    {
        var (conn, ctx, interceptor, logger) = await CreateCtxAsync();
        await using var _ = conn;
        await using var __ = ctx;

        // ActivityListener verifies Activity OperationName == "ToPagedListAsync"
        var startedActivities = new List<string>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "EricksonLopez.Pagination",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = a => startedActivities.Add(a.OperationName)
        };
        ActivitySource.AddActivityListener(activityListener);

        // 1. Empty table with countTotal: true & useApproximateCount: false -> only 1 SQL query (no Skip/Take)
        interceptor.CommandCount = 0;
        var empty1 = await ctx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: false);
        empty1.TotalCount.Should().Be(0);
        interceptor.CommandCount.Should().Be(1);
        startedActivities.Should().Contain("ToPagedListAsync");

        interceptor.CommandCount = 0;
        var emptyProj = await ctx.Entities.ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: false);
        emptyProj.TotalCount.Should().Be(0);
        interceptor.CommandCount.Should().Be(1);

        // Seed 6 rows
        for (int i = 1; i <= 6; i++)
        {
            ctx.Entities.Add(new Round2Entity
            {
                Id = i,
                LongId = i,
                Code = $"C{i}",
                EnumVal = TestState.One,
                Nested = new NestedInfo { SubId = i * 10 }
            });
        }
        await ctx.SaveChangesAsync();

        // 2. Out-of-range page with countTotal: true, useApproximateCount: false -> TotalCount == 6 (not skipAmount = 18!)
        var oob = await ctx.Entities.OrderBy(x => x.Id).ToPagedListAsync(new PaginationParameters { Page = 10, PageSize = 2 }, countTotal: true, useApproximateCount: false);
        oob.TotalCount.Should().Be(6);
        var oobProj = await ctx.Entities.OrderBy(x => x.Id).ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 10, PageSize = 2 }, countTotal: true, useApproximateCount: false);
        oobProj.TotalCount.Should().Be(6);

        // 3. ToPagedListBatchedAsync exact batchSize message & exact termination (2 rows, batchSize 2 -> 1 SQL query, not 2!)
        Action badBatch = () => ctx.Entities.ToPagedListBatchedAsync(0);
        badBatch.Should().Throw<ArgumentOutOfRangeException>().WithMessage("batchSize must be greater than zero.*");

        interceptor.CommandCount = 0;
        var batches = new List<int>();
        await foreach (var b in ctx.Entities.Where(x => x.Id <= 2).OrderBy(x => x.Id).ToPagedListBatchedAsync(batchSize: 2))
            batches.Add(b.Count);
        batches.Should().Equal(2);
        interceptor.CommandCount.Should().Be(1);

        // 4. ToPagedAsyncEnumerable Page = 3, PageSize = 2 -> yields 5, 6 (kills * vs /)
        var streamPage3 = new List<int>();
        await foreach (var e in ctx.Entities.OrderBy(x => x.Id).ToPagedAsyncEnumerable(new PaginationParameters { Page = 3, PageSize = 2 }))
            streamPage3.Add(e.Id);
        streamPage3.Should().Equal(5, 6);

        // 5. ApplySort allowedProperties & Field not found message
        Action sortDisallowed = () => ctx.Entities.ApplySort(new SortParameters { Value = "Id" }, allowedProperties: ["Code"]);
        sortDisallowed.Should().Throw<InvalidOperationException>();
        Action sortMissing = () => ctx.Entities.ApplySort(new SortParameters { Value = "MissingProp" });
        sortMissing.Should().Throw<InvalidOperationException>().WithMessage("Field 'MissingProp' not found.");

        // 6. ApplyFilter null source (with empty FilterParameters!) + options limits on BOTH ApplyFilter overloads
        Action nullFilterSrc = () => ((IQueryable<Round2Entity>)null!).ApplyFilter(new FilterParameters());
        nullFilterSrc.Should().Throw<ArgumentNullException>();

        var customOps = new TestOperatorProvider();
        var filterOpts = new PaginationCoreOptions
        {
            MaxFilterComplexity = 1,
            MaxFilterValueLength = 3,
            MaxPropertyDepth = 1,
            MaxFilterStringLength = 4
        };

        Action complexity1 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=1,LongId=1" }, maxComplexity: 10, options: new PaginationCoreOptions { MaxFilterComplexity = 1 });
        Action complexity2 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=1,LongId=1" }, customOps, maxComplexity: 10, options: new PaginationCoreOptions { MaxFilterComplexity = 1 });
        complexity1.Should().Throw<ArgumentException>();
        complexity2.Should().Throw<ArgumentException>();

        Action valLen1 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Code=1234" }, options: new PaginationCoreOptions { MaxFilterValueLength = 3 });
        Action valLen2 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Code=1234" }, customOps, options: new PaginationCoreOptions { MaxFilterValueLength = 3 });
        valLen1.Should().Throw<ArgumentException>();
        valLen2.Should().Throw<ArgumentException>();

        Action depth1 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Nested.SubId=10" }, options: new PaginationCoreOptions { MaxPropertyDepth = 1 });
        Action depth2 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Nested.SubId=10" }, customOps, options: new PaginationCoreOptions { MaxPropertyDepth = 1 });
        depth1.Should().Throw<InvalidOperationException>();
        depth2.Should().Throw<InvalidOperationException>();

        // MaxPropertyDepth = 4 allows 4-level nested property (kills ?? 3 -> 3!)
        ctx.Entities.ApplyFilter(new FilterParameters { Value = "N1.N2.N3.Val=1" }, options: new PaginationCoreOptions { MaxPropertyDepth = 4 }).Should().NotBeNull();
        ctx.Entities.ApplyFilter(new FilterParameters { Value = "N1.N2.N3.Val=1" }, customOps, options: new PaginationCoreOptions { MaxPropertyDepth = 4 }).Should().NotBeNull();

        // Exact MaxFilterStringLength = 4 succeeds for len 4, fails for len 5
        ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=1" }, options: filterOpts).Should().NotBeNull();
        ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=1" }, customOps, options: filterOpts).Should().NotBeNull();
        Action strLen1 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=10" }, options: filterOpts);
        Action strLen2 = () => ctx.Entities.ApplyFilter(new FilterParameters { Value = "Id=10" }, customOps, options: filterOpts);
        strLen1.Should().Throw<ArgumentException>();
        strLen2.Should().Throw<ArgumentException>();

        // 7. ApplyPaginationLimitsAndLog exact boundaries & warning verification (on DbSet + ProviderAwareQueryable)
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 1, PageSize = 2 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 10 });
        logger.Entries.Should().NotContain(e => e.Message.Contains("PageSize was capped") || e.Message.Contains("deep offset"));

        // PageSize == maxPageSize WITH skipAmount >= threshold enters try block and logs ONLY "deep offset" (NOT "PageSize was capped"!)
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 2, PageSize = 2 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 2 });
        logger.Entries.Should().NotContain(e => e.Message.Contains("PageSize was capped"));
        logger.Entries.Should().Contain(e => e.Message.Contains("deep offset"));

        // PageSize > maxPageSize WITH threshold = 0 enters try block and logs ONLY "PageSize was capped" (NOT "deep offset"!)
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 1, PageSize = 5 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 0 });
        logger.Entries.Should().Contain(e => e.Message.Contains("PageSize was capped"));
        logger.Entries.Should().NotContain(e => e.Message.Contains("deep offset"));

        // PageSize > maxPageSize WITH skipAmount = 0 < threshold = 10 logs ONLY "PageSize was capped" (NOT "deep offset"!)
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 1, PageSize = 5 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 10 });
        logger.Entries.Should().Contain(e => e.Message.Contains("PageSize was capped"));
        logger.Entries.Should().NotContain(e => e.Message.Contains("deep offset"));

        // threshold = 0 with PageSize == maxPageSize suppresses both warnings
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 2, PageSize = 2 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 0 });
        logger.Entries.Should().NotContain(e => e.Message.Contains("PageSize was capped") || e.Message.Contains("deep offset"));

        // PageSize > maxPageSize + skipAmount == threshold logs both warnings via DbSet (source as IInfrastructure)
        logger.Entries.Clear();
        await ctx.Entities.ToPagedListAsync(
            new PaginationParameters { Page = 2, PageSize = 5 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 2 });
        logger.Entries.Should().Contain(e => e.Message.Contains("PageSize was capped"));
        logger.Entries.Should().Contain(e => e.Message.Contains("deep offset"));

        // Also verify Provider-based IInfrastructure<IServiceProvider> resolution (kills ?? remove left / swap)
        logger.Entries.Clear();
        var providerAware = new ProviderAwareQueryable<Round2Entity>(
            ctx.Entities.OrderBy(x => x.Id),
            ((IInfrastructure<IServiceProvider>)ctx.Entities).Instance);
        await providerAware.ToPagedListAsync(
            new PaginationParameters { Page = 2, PageSize = 5 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 2 });
        logger.Entries.Should().Contain(e => e.Message.Contains("PageSize was capped"));
        logger.Entries.Should().Contain(e => e.Message.Contains("deep offset"));

        // Distinct LoggerFactory on source vs source.Provider kills ?? left-to-right swap (QueryableExtensions L640)
        var providerOnlyLogs = new CapturingLoggerFactory();
        var sourceOnlyLogs = new CapturingLoggerFactory();
        var dualInfra = new DualLoggerInfraQueryable<Round2Entity>(
            ctx.Entities.OrderBy(x => x.Id),
            providerSp: new SingleLoggerServiceProvider(providerOnlyLogs),
            sourceSp: new SingleLoggerServiceProvider(sourceOnlyLogs));
        await dualInfra.ToPagedListAsync(
            new PaginationParameters { Page = 2, PageSize = 5 },
            maxPageSize: 2,
            options: new PaginationCoreOptions { DeepOffsetWarningThreshold = 2 });
        providerOnlyLogs.Entries.Should().Contain(e => e.Message.Contains("PageSize was capped"));
        sourceOnlyLogs.Entries.Should().BeEmpty();

        // Unsupported provider exact ArgumentException (including ProviderName "Sqlite") + inner NotSupportedException message
        Func<Task> badProvider = () => ctx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, useApproximateCount: true);
        var ex = (await badProvider.Should().ThrowAsync<ArgumentException>()).Which;
        ex.Message.Should().Contain("Sqlite").And.Contain("Approximate counts are only supported on PostgreSQL (Npgsql), SQL Server, and Oracle.").And.Contain("Pass useApproximateCount: false");
        ex.InnerException.Should().BeOfType<NotSupportedException>().Which.Message.Should().Contain("Approximate count is only supported on PostgreSQL, SQL Server, and Oracle.");
    }

    private sealed class TestOperatorProvider : IFilterOperatorProvider<Round2Entity>
    {
        public IReadOnlyDictionary<string, FilterOperatorHandler<Round2Entity>> Operators { get; }
            = new Dictionary<string, FilterOperatorHandler<Round2Entity>>();
    }

    [Fact]
    public async Task QueryableExtensions_ApproxCount_Schemas_AdjustedCount_Filters_And_Fallbacks_KillMutants()
    {
        // Setup real SQLite file-backed connection wrapped in a SpyApproxDbContext with FakeNpgsql & FakeSqlServer
        await using var sqliteConn = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        await sqliteConn.OpenAsync();
        await using (var setupCtx = new Round2DbContext(new DbContextOptionsBuilder<Round2DbContext>().UseSqlite(sqliteConn).Options))
        {
            await setupCtx.Database.EnsureCreatedAsync();
            for (int i = 1; i <= 4; i++)
                setupCtx.Entities.Add(new Round2Entity { Id = i, Code = $"E{i}", Nested = new NestedInfo { SubId = i } });
            await setupCtx.SaveChangesAsync();
        }

        // Wrap SQLite connection to intercept pg_class / dm_db_partition_stats scalar queries while forwarding SQLite reads
        var logNpg = new CapturingLoggerFactory();
        var npgConn = new ApproxInterceptConnection(sqliteConn, returnValue: 1L); // low approx count (1 < 4 actual rows)
        await using (var npgCtx = new SpyApproxDbContext<FakeNpgsqlProvider>(npgConn, logNpg))
        {
            // Adjusted count: approx=1, actual items=4 -> Math.Max(1, 0 + 4) = 4 (kills false ? Math.Max : count)
            var p1 = await npgCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            p1.TotalCount.Should().Be(4);
            npgConn.LastScalarParams["@schemaName"].Should().Be("public");

            var p1Proj = await npgCtx.Entities.ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            p1Proj.TotalCount.Should().Be(4);

            // Filtered query (Where) -> QueryFilterDetectorVisitor sets HasFilterOrSetOperation = true -> exact count 2 (not 999!) + log warning
            logNpg.Entries.Clear();
            npgConn.ReturnValue = 999L;
            var filteredAware = new DbContextAwareQueryable<Round2Entity>(
                npgCtx.Entities.Where(x => x.Id <= 2),
                ((IInfrastructure<IServiceProvider>)npgCtx.Entities).Instance);
            var filtered = await filteredAware.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            filtered.TotalCount.Should().Be(2);
            logNpg.Entries.Should().Contain(e => e.Message.Contains("Approximate count skipped for"));

            // Stale approxCount == 0 -> exact count 4 + log warning
            logNpg.Entries.Clear();
            npgConn.ReturnValue = 0L;
            var stale = await npgCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            stale.TotalCount.Should().Be(4);
            logNpg.Entries.Should().Contain(e => e.Message.Contains("Statistics may be stale"));

            // OverflowException -> exact count 4 + log warning
            logNpg.Entries.Clear();
            npgConn.ExceptionToThrow = new OverflowException("overflow");
            var over = await npgCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            over.TotalCount.Should().Be(4);
            logNpg.Entries.Should().Contain(e => e.Message.Contains("Overflow computing approximate count"));

            // InvalidOperationException -> exact count 4 + log warning
            logNpg.Entries.Clear();
            npgConn.ExceptionToThrow = new InvalidOperationException("invalid op");
            var invOp = await npgCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            invOp.TotalCount.Should().Be(4);
            logNpg.Entries.Should().Contain(e => e.Message.Contains("due to an invalid operation"));

            // DbException (not cancelled) -> exact count 4 + log warning
            logNpg.Entries.Clear();
            npgConn.ExceptionToThrow = new DummyDbException("db err");
            var dbErr = await npgCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true);
            dbErr.TotalCount.Should().Be(4);
            logNpg.Entries.Should().Contain(e => e.Message.Contains("due to a database error"));

            // Explicit custom schema on FakeNpgsql ("custom_pg") kills ?? "public"
            npgConn.ExceptionToThrow = null;
            npgConn.CancelOnScalar = null;
            npgConn.ReturnValue = 50L;
            var customSchemaPg = await npgCtx.SchemaEntities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, useApproximateCount: true);
            customSchemaPg.TotalCount.Should().Be(50L);
            npgConn.LastScalarParams["@schemaName"].Should().Be("custom_pg");

            // DbException with ALREADY-CANCELLED token -> throws OperationCanceledException BEFORE invoking LongCountAsync fallback (kills L776)
            using var cts = new CancellationTokenSource();
            npgConn.CancelOnScalar = cts;
            var guardQuery = new ThrowOnAsyncExecDbQueryable<Round2Entity>(
                npgCtx.Entities,
                ((IInfrastructure<IServiceProvider>)npgCtx.Entities).Instance);
            Func<Task> cancelledDbEx = () => guardQuery.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true, useApproximateCount: true, cancellationToken: cts.Token);
            await cancelledDbEx.Should().ThrowAsync<OperationCanceledException>();
        }

        // SqlServer default schema "dbo" + explicit custom schema "custom_sql" (kills ?? "dbo")
        var sqlConn = new ApproxInterceptConnection(sqliteConn, returnValue: 50L);
        await using (var sqlCtx = new SpyApproxDbContext<FakeSqlServerProvider>(sqlConn))
        {
            var pSql = await sqlCtx.Entities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, useApproximateCount: true);
            pSql.TotalCount.Should().Be(50L);
            sqlConn.LastScalarParams["@schemaName"].Should().Be("dbo");

            var customSchemaSql = await sqlCtx.SchemaEntities.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, useApproximateCount: true);
            customSchemaSql.TotalCount.Should().Be(50L);
            sqlConn.LastScalarParams["@schemaName"].Should().Be("custom_sql");
        }
    }

    private sealed class DummyDbException : DbException
    {
        public DummyDbException(string message) : base(message) { }
    }

    private sealed class ApproxInterceptConnection : DbConnection
    {
        private readonly DbConnection _inner;
        public object? ReturnValue { get; set; }
        public Exception? ExceptionToThrow { get; set; }
        public CancellationTokenSource? CancelOnScalar { get; set; }
        public int ReaderCommandCount { get; set; }
        public Dictionary<string, object?> LastScalarParams { get; } = new(StringComparer.Ordinal);

        public ApproxInterceptConnection(DbConnection inner, object? returnValue)
        {
            _inner = inner;
            ReturnValue = returnValue;
        }

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get => _inner.ConnectionString; set => _inner.ConnectionString = value ?? string.Empty; }
        public override string Database => _inner.Database;
        public override string DataSource => _inner.DataSource;
        public override string ServerVersion => _inner.ServerVersion;
        public override ConnectionState State => _inner.State;
        public override void ChangeDatabase(string databaseName) => _inner.ChangeDatabase(databaseName);
        public override void Close() => _inner.Close();
        public override void Open() => _inner.Open();
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => _inner.BeginTransaction(isolationLevel);
        protected override DbCommand CreateDbCommand() => new ApproxInterceptCommand(_inner.CreateCommand(), this);

        private sealed class ApproxInterceptCommand : DbCommand
        {
            private readonly DbCommand _cmd;
            private readonly ApproxInterceptConnection _parent;
            public ApproxInterceptCommand(DbCommand cmd, ApproxInterceptConnection parent) { _cmd = cmd; _parent = parent; }
            [System.Diagnostics.CodeAnalysis.AllowNull]
            public override string CommandText { get => _cmd.CommandText; set => _cmd.CommandText = value ?? string.Empty; }
            public override int CommandTimeout { get => _cmd.CommandTimeout; set => _cmd.CommandTimeout = value; }
            public override CommandType CommandType { get => _cmd.CommandType; set => _cmd.CommandType = value; }
            public override bool DesignTimeVisible { get => _cmd.DesignTimeVisible; set => _cmd.DesignTimeVisible = value; }
            public override UpdateRowSource UpdatedRowSource { get => _cmd.UpdatedRowSource; set => _cmd.UpdatedRowSource = value; }
            protected override DbConnection? DbConnection { get => _cmd.Connection; set => _cmd.Connection = value; }
            protected override DbParameterCollection DbParameterCollection => _cmd.Parameters;
            protected override DbTransaction? DbTransaction { get => _cmd.Transaction; set => _cmd.Transaction = value; }
            public override void Cancel() => _cmd.Cancel();
            public override int ExecuteNonQuery() => _cmd.ExecuteNonQuery();
            public override object? ExecuteScalar() => _cmd.ExecuteScalar();
            public override void Prepare() => _cmd.Prepare();
            protected override DbParameter CreateDbParameter() => _cmd.CreateParameter();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
            {
                _parent.ReaderCommandCount++;
                return _cmd.ExecuteReader(behavior);
            }
            public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
            {
                if (CommandText.Contains("pg_class") || CommandText.Contains("dm_db_partition_stats"))
                {
                    _parent.LastScalarParams.Clear();
                    foreach (DbParameter p in _cmd.Parameters)
                        _parent.LastScalarParams[p.ParameterName] = p.Value;
                    if (_parent.CancelOnScalar != null)
                    {
                        _parent.CancelOnScalar.Cancel();
                        throw new DummyDbException("cancelled");
                    }
                    if (_parent.ExceptionToThrow != null) throw _parent.ExceptionToThrow;
                    return Task.FromResult(_parent.ReturnValue);
                }
                return _cmd.ExecuteScalarAsync(cancellationToken);
            }
        }
    }

    // 5. QueryableOptimizedExtensions Command Count & Reordering Loops

    [Fact]
    public async Task QueryableOptimizedExtensions_ThresholdCommandCounts_EmptyNoCount_And_OutOfOrderCompositeReordering()
    {
        var (conn, ctx, interceptor, _) = await CreateCtxAsync();
        await using var _ = conn;
        await using var __ = ctx;

        // 1. Empty 16-col PK with countTotal: true -> strictly 1 SQL command (kills empty block removal)
        interceptor.CommandCount = 0;
        var empty16 = await ctx.SixteenPks.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true);
        empty16.TotalCount.Should().Be(0);
        interceptor.CommandCount.Should().Be(1);

        // Seed 16-col PK & 17-col PK & Entities
        for (int i = 1; i <= 5; i++)
        {
            ctx.SixteenPks.Add(new SixteenPkEntity
            {
                K1 = i,
                K2 = i,
                K3 = i,
                K4 = i,
                K5 = i,
                K6 = i,
                K7 = i,
                K8 = i,
                K9 = i,
                K10 = i,
                K11 = i,
                K12 = i,
                K13 = i,
                K14 = i,
                K15 = i,
                K16 = i
            });
            ctx.Entities.Add(new Round2Entity { Id = i, Code = $"E{i}" });
        }
        ctx.SeventeenPks.Add(new SeventeenPkEntity { K1 = 1 });

        // Composite PK (Bucket, Seq) with shared Bucket=1 and Rank inverse to Seq -> forces out-of-order SQLite return & k=1 mismatch
        for (int i = 1; i <= 4; i++)
        {
            ctx.CompositePks.Add(new CompositePkOrderEntity { Bucket = 1, Seq = i, Rank = 100 - i });
            var sh = new CompositeShadowOrderEntity { Rank = 100 - i, Name = $"S{i}" };
            ctx.Entry(sh).Property("ShadowBucket").CurrentValue = 1;
            ctx.Entry(sh).Property("ShadowSeq").CurrentValue = i;
            ctx.ShadowComposites.Add(sh);
        }
        await ctx.SaveChangesAsync();

        // 2. Null keySelector on generic overload (with PageSize > deferredMaxPageSize to hit early guard L161!)
        Func<Task> nullKeySel = () => ctx.Entities.ToPagedListDeferredAsync<Round2Entity, int>(
            null!, new PaginationParameters { Page = 1, PageSize = 100 }, deferredMaxPageSize: 50);
        await nullKeySel.Should().ThrowAsync<ArgumentNullException>();

        // 2b. dbContext / FindEntityTypeSafe / FindEntityTypeFromExpression resolution paths (L65, L67, L113, L120, L127):
        //     - ProviderAwareQueryable (source.Provider is IInfrastructure, source is not) -> 3 deferred commands
        interceptor.CommandCount = 0;
        var deferredViaProvider = await new ProviderAwareQueryable<Round2Entity>(
            ctx.Entities.OrderBy(x => x.Id),
            ((IInfrastructure<IServiceProvider>)ctx.Entities).Instance)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        deferredViaProvider.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        //     - FromSqlRaw (no EntityQueryRootExpression -> FindEntityTypeFromExpression returns null, FindEntityTypeSafe succeeds) -> 3 deferred commands
        interceptor.CommandCount = 0;
        var deferredFromSql = await ctx.Entities.FromSqlRaw("SELECT * FROM Entities")
            .OrderBy(x => x.Id)
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        deferredFromSql.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        //     - Custom 0-arg MethodCallExpression root (FindEntityTypeFromExpression L120 call.Arguments.Count > 0 vs >= 0) -> falls back safely
        var memList = AsAsyncQueryable(ctx.Entities.ToList());
        var zeroArgExpr = Expression.Call(Expression.Constant(new ZeroArgSourceHolder(memList)), typeof(ZeroArgSourceHolder).GetMethod(nameof(ZeroArgSourceHolder.Get))!);
        var zeroArgQuery = new ZeroArgExpressionQueryable<Round2Entity>(memList, zeroArgExpr);
        var zeroArgRes = await zeroArgQuery.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        zeroArgRes.Should().HaveCount(2);

        //     - 0-arg root + IInfrastructure dbContext resolution (FindEntityTypeFromExpression returns null -> FindEntityTypeSafe resolves Round2Entity;
        //       kills QueryableOptimizedExtensions L65 x3, L67, L113):
        var ctxSp = ((IInfrastructure<IServiceProvider>)ctx.Entities).Instance;
        await using var emptyConn = new SqliteConnection("DataSource=:memory:");
        await emptyConn.OpenAsync();
        await using var emptyModelCtx = new EmptyModelDbContext(new DbContextOptionsBuilder<EmptyModelDbContext>().UseSqlite(emptyConn).Options);
        var emptyCtxSp = ((IInfrastructure<IServiceProvider>)emptyModelCtx).Instance;

        var zProvOnly = new ZeroArgExpressionQueryable<Round2Entity>(memList, zeroArgExpr, providerSp: ctxSp, replaceTarget: zeroArgExpr);
        var zProvRes = await zProvOnly.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        zProvRes.Should().HaveCount(2);
        zProvOnly.RecordedMethods.Should().Contain(nameof(Queryable.Select));

        var zSrcOnly = new ZeroArgInfraExpressionQueryable<Round2Entity>(memList, zeroArgExpr, providerSp: null, sourceSp: ctxSp, replaceTarget: zeroArgExpr);
        var zSrcRes = await zSrcOnly.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        zSrcRes.Should().HaveCount(2);
        zSrcOnly.RecordedMethods.Should().Contain(nameof(Queryable.Select));

        var zDual = new ZeroArgInfraExpressionQueryable<Round2Entity>(memList, zeroArgExpr, providerSp: ctxSp, sourceSp: emptyCtxSp, replaceTarget: zeroArgExpr);
        var zDualRes = await zDual.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        zDualRes.Should().HaveCount(2);
        zDual.RecordedMethods.Should().Contain(nameof(Queryable.Select));

        //     - Unwrapped EF OrderBy(EntityQueryRoot) without IInfrastructure (dbContext == null -> FindEntityTypeFromExpression succeeds!) -> 3 deferred commands
        interceptor.CommandCount = 0;
        var noInfraOrdered = new NoInfraAsyncQueryable<Round2Entity>(ctx.Entities.OrderBy(x => x.Id));
        var deferredViaExpr = await noInfraOrdered.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        deferredViaExpr.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        // 3. Exact deferredMaxPageSize == 2 boundary (runs 3 deferred commands), vs PageSize = 3 > 2 (runs 2 fallback commands),
        //    and maxPageSize clamping (PageSize = 5, maxPageSize = 2 -> returns 2 items, deferred)
        interceptor.CommandCount = 0;
        var atBoundary = await ctx.Entities.OrderBy(x => x.Id).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, deferredMaxPageSize: 2);
        atBoundary.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        interceptor.CommandCount = 0;
        var clampedBoundary = await ctx.Entities.OrderBy(x => x.Id).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, maxPageSize: 2, deferredMaxPageSize: 2);
        clampedBoundary.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        interceptor.CommandCount = 0;
        var overBoundary = await ctx.Entities.OrderBy(x => x.Id).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 3 }, countTotal: true, deferredMaxPageSize: 2);
        overBoundary.Should().HaveCount(3);
        interceptor.CommandCount.Should().Be(2);

        // Generic overload exact boundary
        interceptor.CommandCount = 0;
        var genAtBoundary = await ctx.Entities.OrderBy(x => x.Id).ToPagedListDeferredAsync(
            x => x.Id, new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true, deferredMaxPageSize: 2);
        genAtBoundary.Should().HaveCount(2);
        interceptor.CommandCount.Should().Be(3);

        interceptor.CommandCount = 0;
        var genOverBoundary = await ctx.Entities.OrderBy(x => x.Id).ToPagedListDeferredAsync(
            x => x.Id, new PaginationParameters { Page = 1, PageSize = 3 }, countTotal: true, deferredMaxPageSize: 2);
        genOverBoundary.Should().HaveCount(3);
        interceptor.CommandCount.Should().Be(2);

        // 4. 16-col PK uses deferred (3 commands) vs 17-col PK falls back (2 commands)
        interceptor.CommandCount = 0;
        await ctx.SixteenPks.OrderBy(x => x.K1).ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        interceptor.CommandCount.Should().Be(3);

        interceptor.CommandCount = 0;
        await ctx.SeventeenPks.OrderBy(x => x.K1).ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        interceptor.CommandCount.Should().Be(2);

        // 5. Composite PK countTotal: false -> out-of-range empty page has TotalCount == null & HasNextPage == false;
        //    last non-empty page has HasNextPage == false
        var compEmptyNoCount = await ctx.SixteenPks.OrderBy(x => x.K1).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 10, PageSize = 2 }, countTotal: false);
        compEmptyNoCount.Should().BeEmpty();
        compEmptyNoCount.TotalCount.Should().BeNull();
        compEmptyNoCount.HasNextPage.Should().BeFalse();

        var compLastNoCount = await ctx.SixteenPks.OrderBy(x => x.K1).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 3, PageSize = 2 }, countTotal: false);
        compLastNoCount.Should().ContainSingle();
        compLastNoCount.HasNextPage.Should().BeFalse();

        // 6. Out-of-order composite PK & shadow composite PK via ReversingWhereQueryable
        //    guarantees remaining/remainingRows are reversed relative to pagedKeys -> kills match=false, break, idx--, idx<=Count!
        var revComp = new ReversingWhereDbContextQueryable<CompositePkOrderEntity>(
            ctx.CompositePks.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.CompositePks).Instance);
        var reordered = await revComp.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        reordered.Select(x => x.Seq).Should().Equal(4, 3, 2, 1);

        // Verify composite filterLambda uses Expression.AndAlso for multi-column PK (kills L435)
        var whereExpr = ((ReversingWhereProvider<CompositePkOrderEntity>)revComp.Provider).CapturedWhereExpressions.Should().ContainSingle().Subject;
        var whereLambda = (LambdaExpression)((UnaryExpression)((MethodCallExpression)whereExpr).Arguments[1]).Operand;
        var outerOr = whereLambda.Body.Should().BeAssignableTo<BinaryExpression>().Which;
        outerOr.NodeType.Should().Be(ExpressionType.OrElse);
        outerOr.Right.NodeType.Should().Be(ExpressionType.AndAlso);

        // 16-col shadow PK kills k <= pkProperties.Count (L460)
        for (int i = 1; i <= 2; i++)
        {
            var sh16 = new SixteenShadowPkEntity { Rank = i, Name = $"Sh16-{i}" };
            for (int c = 1; c <= 16; c++)
                ctx.Entry(sh16).Property($"S{c}").CurrentValue = i * 10 + c;
            ctx.SixteenShadowPks.Add(sh16);
        }
        await ctx.SaveChangesAsync();
        var sh16Page = await ctx.SixteenShadowPks.OrderBy(x => x.Rank).ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        sh16Page.Select(x => x.Name).Should().Equal("Sh16-1", "Sh16-2");

        // Duplicate composite PK rows in remaining kill remaining.RemoveAt(idx) (L497)
        var dupSamePkData = new ZeroArgAsyncProvider<CompositePkOrderEntity>.DeferredMemAsyncQueryable<CompositePkOrderEntity>(
            new[]
            {
                new CompositePkOrderEntity { Bucket = 1, Seq = 4, Rank = 1 },
                new CompositePkOrderEntity { Bucket = 1, Seq = 4, Rank = 2 }
            }.AsQueryable(),
            ctxSp);
        var dupSamePkRes = await dupSamePkData.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false);
        dupSamePkRes.Select(x => x.Rank).Should().Equal(1, 2);

        var revShadow = new ReversingWhereDbContextQueryable<CompositeShadowOrderEntity>(
            ctx.ShadowComposites.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.ShadowComposites).Instance);
        var reorderedShadow = await revShadow.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        reorderedShadow.Select(x => x.Name).Should().Equal("S4", "S3", "S2", "S1");

        // 6b. Missing row in Where(filter) kills idx <= remaining.Count / remainingRows.Count (L456, L482)
        var missingRowComp = new ReversingWhereDbContextQueryable<CompositePkOrderEntity>(
            ctx.CompositePks.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.CompositePks).Instance,
            dropFirstOnWhere: true);
        var missingCompRes = await missingRowComp.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        missingCompRes.Should().HaveCount(3);

        var missingRowShadow = new ReversingWhereDbContextQueryable<CompositeShadowOrderEntity>(
            ctx.ShadowComposites.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.ShadowComposites).Instance,
            dropFirstOnWhere: true);
        var missingShadowRes = await missingRowShadow.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        missingShadowRes.Should().HaveCount(3);

        // 6c. Duplicate keys in Where(filter) kills RemoveAt(idx) & break; (L471, L472, L497, L498)
        var dupComp = new ReversingWhereDbContextQueryable<CompositePkOrderEntity>(
            ctx.CompositePks.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.CompositePks).Instance,
            duplicateLastOnWhere: true);
        var dupCompRes = await dupComp.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        dupCompRes.Select(x => x.Seq).Should().Equal(4, 3, 2, 1);

        var dupShadow = new ReversingWhereDbContextQueryable<CompositeShadowOrderEntity>(
            ctx.ShadowComposites.OrderBy(x => x.Rank),
            ((IInfrastructure<IServiceProvider>)ctx.ShadowComposites).Instance,
            duplicateLastOnWhere: true);
        var dupShadowRes = await dupShadow.ToPagedListDeferredAsync(
            new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
        dupShadowRes.Select(x => x.Name).Should().Equal("S4", "S3", "S2", "S1");

        // 6d. Single-key FetchEntitiesByKeysAsync queue.Count > 0 guard (L333): 2 duplicate keys in pagedKeys, only 1 returned by Where -> must not throw Queue empty
        var missingDupSingle = new SingleKeyDropOneQueryable<Round2Entity>(ctx.Entities.OrderBy(x => x.Id));
        var missingSingleRes = await missingDupSingle.ToPagedListDeferredAsync(x => x.LongId, new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: false);
        missingSingleRes.Should().ContainSingle();

        // 7. Keyless entity falls back to standard ToPagedListAsync; ArgumentOutOfRange message check on deferred
        Func<Task> deepSkipMsg = () => ctx.Entities.ToPagedListDeferredAsync(new PaginationParameters { Page = int.MaxValue, PageSize = 10 });
        await deepSkipMsg.Should().ThrowAsync<ArgumentOutOfRangeException>()
            .WithMessage("Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.*");
    }

    private sealed class NoInfraAsyncProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public NoInfraAsyncProvider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(Expression expression) => new NoInfraAsyncQueryable<T>(_inner.Provider.CreateQuery<T>(expression));
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new NoInfraAsyncQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression));
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => ((Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)_inner.Provider).ExecuteAsync<TResult>(expression, cancellationToken);
    }

    private sealed class NoInfraAsyncQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public NoInfraAsyncQueryable(IQueryable<T> inner)
        {
            _inner = inner;
            Provider = new NoInfraAsyncProvider<T>(inner);
        }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class ReversingWhereProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        private readonly bool _dropFirst;
        private readonly bool _duplicateLast;
        public List<Expression> CapturedWhereExpressions { get; } = new();
        public ReversingWhereProvider(IQueryable<T> inner, bool dropFirst = false, bool duplicateLast = false)
        {
            _inner = inner;
            _dropFirst = dropFirst;
            _duplicateLast = duplicateLast;
        }
        public IQueryable CreateQuery(Expression expression) => new ReversingWhereQueryable<T>(_inner.Provider.CreateQuery<T>(expression), ContainsWhere(expression), _dropFirst, _duplicateLast);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            if (expression is MethodCallExpression m && m.Method.Name == nameof(Queryable.Where))
                CapturedWhereExpressions.Add(expression);
            return new ReversingWhereQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression), ContainsWhere(expression), _dropFirst, _duplicateLast);
        }
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => ((Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)_inner.Provider).ExecuteAsync<TResult>(expression, cancellationToken);
        private static bool ContainsWhere(Expression expr)
        {
            while (expr is MethodCallExpression m)
            {
                if (m.Method.Name == nameof(Queryable.Where)) return true;
                if (m.Arguments.Count == 0) break;
                expr = m.Arguments[0];
            }
            return false;
        }
    }

    private sealed class ReversingWhereQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        private readonly bool _reverse;
        private readonly bool _dropFirst;
        private readonly bool _duplicateLast;
        public ReversingWhereQueryable(IQueryable<T> inner, bool reverse = false, bool dropFirst = false, bool duplicateLast = false)
        {
            _inner = inner;
            _reverse = reverse;
            _dropFirst = dropFirst;
            _duplicateLast = duplicateLast;
            Provider = new ReversingWhereProvider<T>(inner, dropFirst, duplicateLast);
        }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => (_reverse ? _inner.AsEnumerable().Reverse() : _inner).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            if (!_reverse)
            {
                await foreach (var item in ((IAsyncEnumerable<T>)_inner).WithCancellation(cancellationToken))
                    yield return item;
                yield break;
            }
            var list = new List<T>();
            await foreach (var item in ((IAsyncEnumerable<T>)_inner).WithCancellation(cancellationToken))
                list.Add(item);
            if (_dropFirst && list.Count > 0)
            {
                list.RemoveAt(0);
            }
            if (_duplicateLast && list.Count > 1)
            {
                list.Add(list[0]);
            }
            for (int i = list.Count - 1; i >= 0; i--)
                yield return list[i];
        }
    }

    private sealed class ReversingWhereDbContextQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public ReversingWhereDbContextQueryable(IQueryable<T> inner, IServiceProvider sp, bool dropFirstOnWhere = false, bool duplicateLastOnWhere = false)
        {
            _inner = inner;
            Instance = sp;
            Provider = new ReversingWhereProvider<T>(inner, dropFirstOnWhere, duplicateLastOnWhere);
        }
        public IServiceProvider Instance { get; }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class ThrowOnAsyncExecProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public ThrowOnAsyncExecProvider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(Expression expression) => _inner.Provider.CreateQuery(expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => _inner.Provider.CreateQuery<TElement>(expression);
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("LongCountAsync fallback must not be called when CancellationToken is already cancelled.");
    }

    private sealed class ThrowOnAsyncExecDbQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public ThrowOnAsyncExecDbQueryable(IQueryable<T> inner, IServiceProvider sp)
        {
            _inner = inner;
            Instance = sp;
            Provider = new ThrowOnAsyncExecProvider<T>(inner);
        }
        public IServiceProvider Instance { get; }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class ZeroArgSourceHolder
    {
        private readonly IQueryable<Round2Entity> _inner;
        public ZeroArgSourceHolder(IQueryable<Round2Entity> inner) => _inner = inner;
        public IQueryable<Round2Entity> Get() => _inner;
    }

    private sealed class SingleLoggerServiceProvider : IServiceProvider
    {
        private readonly ILoggerFactory _loggerFactory;
        public SingleLoggerServiceProvider(ILoggerFactory loggerFactory) => _loggerFactory = loggerFactory;
        public object? GetService(Type serviceType) => serviceType == typeof(ILoggerFactory) ? _loggerFactory : null;
    }

    private sealed class DualLoggerInfraQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>, IInfrastructure<IServiceProvider>
    {
        private readonly IQueryable<T> _inner;
        public DualLoggerInfraQueryable(IQueryable<T> inner, IServiceProvider providerSp, IServiceProvider sourceSp)
        {
            _inner = inner;
            Instance = sourceSp;
            Provider = new ProviderAwareQueryProvider<T>(inner, providerSp);
        }
        public IServiceProvider Instance { get; }
        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class ZeroArgAsyncProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        private readonly Expression? _replaceTarget;
        public List<string> RecordedMethods { get; }
        public ZeroArgAsyncProvider(IQueryable<T> inner, Expression? replaceTarget = null, List<string>? recordedMethods = null)
        {
            _inner = inner;
            _replaceTarget = replaceTarget;
            RecordedMethods = recordedMethods ?? new List<string>();
        }
        public IQueryable CreateQuery(Expression expression) => new DeferredMemSubQueryable<T>(_inner.Provider.CreateQuery<T>(expression), RecordedMethods);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            if (expression is MethodCallExpression m)
            {
                RecordedMethods.Add(m.Method.Name);
                if (m.Arguments.Count > 0)
                {
                    var target = _replaceTarget ?? m.Arguments[0];
                    var replaced = new ReplaceRootVisitor(target, _inner.Expression).Visit(expression) ?? expression;
                    return new DeferredMemSubQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(replaced), RecordedMethods);
                }
            }
            return new DeferredMemSubQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression), RecordedMethods);
        }
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            if (typeof(TResult) == typeof(Task<long>))
            {
                var replaced = _replaceTarget != null
                    ? new ReplaceRootVisitor(_replaceTarget, _inner.Expression).Visit(expression)
                    : expression;
                if (replaced is MethodCallExpression mc && mc.Arguments.Count > 0 && mc.Method.Name == nameof(Queryable.LongCount))
                {
                    var count = _inner.Provider.Execute<long>(mc);
                    return (TResult)(object)Task.FromResult(count);
                }
                return (TResult)(object)Task.FromResult((long)_inner.Count());
            }
            throw new NotSupportedException();
        }
        private sealed class ReplaceRootVisitor : ExpressionVisitor
        {
            private readonly Expression _target;
            private readonly Expression _replacement;
            public ReplaceRootVisitor(Expression target, Expression replacement) { _target = target; _replacement = replacement; }
            public override Expression? Visit(Expression? node) => ReferenceEquals(node, _target) ? _replacement : base.Visit(node);
        }

        private sealed class DeferredMemSubProvider<TElem> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
        {
            private readonly IQueryable<TElem> _inner;
            private readonly List<string> _recorded;
            public DeferredMemSubProvider(IQueryable<TElem> inner, List<string> recorded) { _inner = inner; _recorded = recorded; }
            public IQueryable CreateQuery(Expression expression) => new DeferredMemSubQueryable<TElem>(_inner.Provider.CreateQuery<TElem>(expression), _recorded);
            public IQueryable<TNext> CreateQuery<TNext>(Expression expression)
            {
                if (expression is MethodCallExpression m) _recorded.Add(m.Method.Name);
                return new DeferredMemSubQueryable<TNext>(_inner.Provider.CreateQuery<TNext>(expression), _recorded);
            }
            public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
            public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
            public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            {
                if (typeof(TResult) == typeof(Task<long>))
                    return (TResult)(object)Task.FromResult((long)_inner.Count());
                throw new NotSupportedException();
            }
        }

        private sealed class DeferredMemSubQueryable<TElem> : IOrderedQueryable<TElem>, IAsyncEnumerable<TElem>
        {
            private readonly IQueryable<TElem> _inner;
            public DeferredMemSubQueryable(IQueryable<TElem> inner, List<string> recorded)
            {
                _inner = inner;
                Provider = new DeferredMemSubProvider<TElem>(inner, recorded);
            }
            public Type ElementType => typeof(TElem);
            public Expression Expression => _inner.Expression;
            public IQueryProvider Provider { get; }
            public IEnumerator<TElem> GetEnumerator() => _inner.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            public async IAsyncEnumerator<TElem> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            {
                foreach (var item in _inner) yield return item;
                await Task.CompletedTask;
            }
        }

        public sealed class DeferredMemAsyncQueryable<TElem> : IOrderedQueryable<TElem>, IAsyncEnumerable<TElem>, IInfrastructure<IServiceProvider>
        {
            private readonly IQueryable<TElem> _inner;
            public DeferredMemAsyncQueryable(IQueryable<TElem> inner, IServiceProvider sp)
            {
                _inner = inner;
                Instance = sp;
                Provider = new DeferredMemSubProvider<TElem>(inner, new List<string>());
            }
            public IServiceProvider Instance { get; }
            public Type ElementType => typeof(TElem);
            public Expression Expression => _inner.Expression;
            public IQueryProvider Provider { get; }
            public IEnumerator<TElem> GetEnumerator() => _inner.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            public async IAsyncEnumerator<TElem> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            {
                foreach (var item in _inner) yield return item;
                await Task.CompletedTask;
            }
        }
    }

    private sealed class ZeroArgInfraAsyncProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider, IInfrastructure<IServiceProvider>
    {
        private readonly ZeroArgAsyncProvider<T> _inner;
        public ZeroArgInfraAsyncProvider(ZeroArgAsyncProvider<T> inner, IServiceProvider sp) { _inner = inner; Instance = sp; }
        public IServiceProvider Instance { get; }
        public IQueryable CreateQuery(Expression expression) => _inner.CreateQuery(expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => _inner.CreateQuery<TElement>(expression);
        public object? Execute(Expression expression) => _inner.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => _inner.ExecuteAsync<TResult>(expression, cancellationToken);
    }

    private class ZeroArgExpressionQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        private readonly ZeroArgAsyncProvider<T> _zeroProvider;
        public ZeroArgExpressionQueryable(
            IQueryable<T> inner,
            Expression expr,
            IServiceProvider? providerSp = null,
            Expression? replaceTarget = null)
        {
            _inner = inner;
            Expression = expr;
            _zeroProvider = new ZeroArgAsyncProvider<T>(inner, replaceTarget);
            Provider = providerSp != null ? new ZeroArgInfraAsyncProvider<T>(_zeroProvider, providerSp) : _zeroProvider;
        }
        public List<string> RecordedMethods => _zeroProvider.RecordedMethods;
        public Type ElementType => typeof(T);
        public Expression Expression { get; }
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => ((IAsyncEnumerable<T>)_inner).GetAsyncEnumerator(cancellationToken);
    }

    private sealed class ZeroArgInfraExpressionQueryable<T> : ZeroArgExpressionQueryable<T>, IInfrastructure<IServiceProvider>
    {
        public ZeroArgInfraExpressionQueryable(
            IQueryable<T> inner,
            Expression expr,
            IServiceProvider? providerSp,
            IServiceProvider sourceSp,
            Expression? replaceTarget = null)
            : base(inner, expr, providerSp, replaceTarget)
        {
            Instance = sourceSp;
        }
        public IServiceProvider Instance { get; }
    }

    private sealed class SingleKeyDropOneProvider<T> : Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public SingleKeyDropOneProvider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(Expression expression) => new SingleKeyDropOneQueryable<T>(_inner.Provider.CreateQuery<T>(expression), expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
            => new SingleKeyDropOneQueryable<TElement>(_inner.Provider.CreateQuery<TElement>(expression), expression);
        public object? Execute(Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Provider.Execute<TResult>(expression);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => ((Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider)_inner.Provider).ExecuteAsync<TResult>(expression, cancellationToken);
    }

    private sealed class SingleKeyDropOneQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        private readonly Expression? _expr;
        public SingleKeyDropOneQueryable(IQueryable<T> inner, Expression? expr = null)
        {
            _inner = inner;
            _expr = expr;
            Provider = new SingleKeyDropOneProvider<T>(inner);
        }
        public Type ElementType => typeof(T);
        public Expression Expression => _expr ?? _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            bool isSelectKeys = typeof(T) == typeof(long);
            bool isWhere = _expr != null && _expr.ToString().Contains("Contains(");
            int idx = 0;
            await foreach (var item in ((IAsyncEnumerable<T>)_inner).WithCancellation(cancellationToken))
            {
                if (isSelectKeys)
                {
                    yield return (T)(object)0L; // Force duplicate key 0L, 0L matching LongId == 0L
                }
                else if (isWhere)
                {
                    if (idx++ == 0) yield return item; // Return only 1 entity for 2 keys
                }
                else
                {
                    yield return item;
                }
            }
        }
    }
}
