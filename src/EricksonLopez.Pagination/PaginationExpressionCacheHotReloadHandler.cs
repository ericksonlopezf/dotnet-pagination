// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;

[assembly: MetadataUpdateHandler(typeof(EricksonLopez.Pagination.PaginationExpressionCacheHotReloadHandler))]

namespace EricksonLopez.Pagination;

[ExcludeFromCodeCoverage]
internal static class PaginationExpressionCacheHotReloadHandler
{
    /// <summary>
    /// Invoked by the Hot Reload infrastructure when application metadata is updated.
    /// Clears all compiled expression and filterable metadata caches so that subsequent filter/sort operations
    /// rebuild expressions against the updated types.
    /// </summary>
    internal static void UpdateApplication(Type[]? updatedTypes)
    {
        PaginationExpressionCache.Clear();
        Internal.FilterPredicateBuilder.ClearCache(updatedTypes);
    }

    /// <summary>
    /// Invoked by the Hot Reload infrastructure during a clear-metadata phase.
    /// </summary>
    internal static void ClearCache(Type[]? updatedTypes)
    {
        PaginationExpressionCache.Clear();
        Internal.FilterPredicateBuilder.ClearCache(updatedTypes);
    }
}
