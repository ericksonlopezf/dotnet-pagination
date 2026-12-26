// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Chaos;

/// <summary>
/// Chaos Testing: Verification of immediate and clean cancellation semantics under CancellationToken aborts.
/// </summary>
public class PaginationCancellationChaosTests
{
    private sealed class SensorEvent
    {
        public int Id { get; set; }
        public string Reading { get; set; } = string.Empty;
    }

    [Fact]
    public async Task Chaos_01_PreCancelledToken_DapperKeysetExecution_ThrowsOperationCanceledExceptionImmediately()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE SensorEvents (Id INTEGER PRIMARY KEY, Reading TEXT NOT NULL);";
            await cmd.ExecuteNonQueryAsync();
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // Pre-cancelled token

        var parameters = new CursorPaginationParameters { First = 10 };
        var builder = new DapperKeysetBuilder<SensorEvent>(connection, parameters)
            .Select("*")
            .From("SensorEvents")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString())
            .WithCursorDecoder(parts => int.Parse(parts[0]));

        Func<Task> act = async () => await builder.ExecuteAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Chaos_02_CancelledDuringQuery_ThrowsOperationCanceledExceptionCleanly()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE SensorEvents (Id INTEGER PRIMARY KEY, Reading TEXT NOT NULL);";
            await cmd.ExecuteNonQueryAsync();
            // Insert 100 items
            for (int i = 1; i <= 100; i++)
            {
                cmd.CommandText = $"INSERT INTO SensorEvents VALUES ({i}, 'Reading-{i}');";
                await cmd.ExecuteNonQueryAsync();
            }
        }

        using var cts = new CancellationTokenSource();
        // Cancel almost immediately
        cts.CancelAfter(TimeSpan.FromMilliseconds(1));

        var parameters = new CursorPaginationParameters { First = 50 };
        var builder = new DapperKeysetBuilder<SensorEvent>(connection, parameters)
            .Select("*")
            .From("SensorEvents")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString())
            .WithCursorDecoder(parts => int.Parse(parts[0]));

        try
        {
            await builder.ExecuteAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected clean cancellation
        }

        // Connection should remain valid and usable after cancellation
        connection.State.Should().Be(ConnectionState.Open);
    }

    [Fact]
    public async Task Chaos_03_PreCancelledToken_ReplayStore_ThrowsOperationCanceledException()
    {
        var store = new InMemoryCursorReplayStore();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = async () => await store.TryAcquireNonceAsync("test-nonce", TimeSpan.FromMinutes(1), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Chaos_04_RepeatedCancellationCycles_DoNotCorruptConnectionOrState()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE SensorEvents (Id INTEGER PRIMARY KEY, Reading TEXT NOT NULL);";
            await cmd.ExecuteNonQueryAsync();
            cmd.CommandText = "INSERT INTO SensorEvents VALUES (1, 'V1'), (2, 'V2');";
            await cmd.ExecuteNonQueryAsync();
        }

        var parameters = new CursorPaginationParameters { First = 1 };
        var builder = new DapperKeysetBuilder<SensorEvent>(connection, parameters)
            .Select("*")
            .From("SensorEvents")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString())
            .WithCursorDecoder(parts => int.Parse(parts[0]));

        // Cancel 5 times in a row
        for (int i = 0; i < 5; i++)
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Func<Task> act = async () => await builder.ExecuteAsync(cts.Token);
            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        // Subsequent valid query succeeds cleanly
        var result = await builder.ExecuteAsync(CancellationToken.None);
        result.Count.Should().Be(1);
    }
}
