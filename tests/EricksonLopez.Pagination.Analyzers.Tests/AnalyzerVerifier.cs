// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;

namespace EricksonLopez.Pagination.Analyzers.Tests;

public static class AnalyzerTestVerifier<TAnalyzer> where TAnalyzer : DiagnosticAnalyzer, new()
{
    private const string PaginationMockSource = """
        namespace EricksonLopez.Pagination.Abstractions
        {
            public interface ICursorEncoder {}
        }

        namespace EricksonLopez.Pagination
        {
            public struct SortParameters
            {
                public string? Sort { get; set; }
                public SortParameters(string? sort) => Sort = sort;
            }

            public struct PaginationParameters
            {
                public int Page { get; set; }
                public int PageSize { get; set; }
            }

            public struct CursorPaginationParameters
            {
                public int? First { get; set; }
                public string? After { get; set; }
            }

            public class KeysetBuilder
            {
                public KeysetBuilder Ascending<T>(System.Linq.Expressions.Expression<System.Func<string, T>> expr) => this;
                public KeysetBuilder Descending<T>(System.Linq.Expressions.Expression<System.Func<string, T>> expr) => this;
                public KeysetBuilder WithTenant(string tenantId) => this;
                public System.Threading.Tasks.Task<object> ToCursorPagedListAsync() => System.Threading.Tasks.Task.FromResult<object>(null!);
            }

            public static class PaginationExtensions
            {
                public static System.Threading.Tasks.Task<object> ToPagedListAsync<T>(this System.Linq.IQueryable<T> query, PaginationParameters parameters, string? sort = null) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static System.Threading.Tasks.Task<object> ToPagedListAsync<T>(this System.Linq.IQueryable<T> query, PaginationParameters parameters, SortParameters sort) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static System.Threading.Tasks.Task<object> ToPagedListAsync<T>(this System.Collections.Generic.IEnumerable<T> query, PaginationParameters parameters, string? sort = null) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static System.Threading.Tasks.Task<object> ToPagedListAsync<T>(this System.Collections.Generic.IEnumerable<T> query, PaginationParameters parameters, SortParameters sort) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static System.Threading.Tasks.Task<object> ToPagedListDeferredAsync<T>(this System.Linq.IQueryable<T> query, PaginationParameters parameters) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static System.Threading.Tasks.Task<object> ToCursorPagedListAsync<T>(this System.Linq.IQueryable<T> query, CursorPaginationParameters parameters, EricksonLopez.Pagination.Abstractions.ICursorEncoder? cursorEncoder = null) => System.Threading.Tasks.Task.FromResult<object>(null!);
                public static object ToCursorPagedList<T>(this System.Linq.IQueryable<T> query, CursorPaginationParameters parameters, EricksonLopez.Pagination.Abstractions.ICursorEncoder? cursorEncoder = null) => null!;
                public static KeysetBuilder Keyset<T>(this System.Linq.IQueryable<T> query, CursorPaginationParameters parameters, int defaultPageSize = 10, EricksonLopez.Pagination.Abstractions.ICursorEncoder? cursorEncoder = null) => new KeysetBuilder();
            }
        }
        """;

    public static DiagnosticResult Diagnostic(string diagnosticId)
        => CSharpAnalyzerVerifier<TAnalyzer, DefaultVerifier>.Diagnostic(diagnosticId);

    public static Task VerifyAnalyzerAsync(string source, params DiagnosticResult[] expected)
        => VerifyAnalyzerAsync(source, null, expected);

    public static async Task VerifyAnalyzerAsync(
        string source,
        IReadOnlyDictionary<string, string>? globalAnalyzerConfigOptions,
        params DiagnosticResult[] expected)
    {
        var test = new CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
        {
            TestCode = source,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
            CompilerDiagnostics = CompilerDiagnostics.None
        };
        test.TestState.Sources.Add(PaginationMockSource);

        if (globalAnalyzerConfigOptions is not null && globalAnalyzerConfigOptions.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine("is_global = true");
            foreach (var kvp in globalAnalyzerConfigOptions)
            {
                sb.AppendLine($"{kvp.Key} = {kvp.Value}");
            }
            test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", SourceText.From(sb.ToString(), Encoding.UTF8)));
        }

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync(CancellationToken.None);
    }
}
