// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EricksonLopez.Pagination.EntityFrameworkCore;

/// <summary>
/// Provides advanced, optimized extension methods for EF Core paginated results.
/// </summary>
public static class QueryableOptimizedExtensions
{
    /// <summary>
    /// Materializes the query into a <see cref="PagedList{T}"/> using the deferred join pattern
    /// by automatically extracting the entity's primary key (single or composite) from EF Core's <see cref="IModel"/>.
    /// Falls back safely to standard pagination for keyless entities or non-entity projections.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable to paginate.</param>
    /// <param name="parameters">The pagination parameters defining page and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <param name="deferredMaxPageSize">The threshold above which deferred pagination falls back to standard offset pagination.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF Core deferred key pagination resolves key types dynamically when IsAotCompatible is false.")]
    public static Task<IPagedList<T>> ToPagedListDeferredAsync<T>(
        this IQueryable<T> source,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        CancellationToken cancellationToken = default,
        int deferredMaxPageSize = 50)
    {
        ArgumentNullException.ThrowIfNull(source);

        var effectivePageSize = maxPageSize.HasValue
            ? Math.Min(parameters.PageSize, maxPageSize.Value)
            : parameters.PageSize;

        if (effectivePageSize > deferredMaxPageSize)
        {
            return source.ToPagedListAsync(parameters, countTotal, maxPageSize, cancellationToken: cancellationToken);
        }

        long skip = ((long)parameters.Page - 1L) * effectivePageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }

        var dbContext = (source.Provider as IInfrastructure<IServiceProvider>)?.GetService<ICurrentDbContext>()?.Context
            ?? (source as IInfrastructure<IServiceProvider>)?.GetService<ICurrentDbContext>()?.Context;
        var entityType = FindEntityTypeSafe(dbContext?.Model, typeof(T))
            ?? FindEntityTypeFromExpression(source.Expression, typeof(T));
        var primaryKey = entityType?.FindPrimaryKey();

        if (primaryKey == null || primaryKey.Properties.Count == 0 || primaryKey.Properties.Count > 16)
        {
            return source.ToPagedListAsync(parameters, countTotal, maxPageSize, cancellationToken: cancellationToken);
        }

        if (primaryKey.Properties.Count == 1)
        {
            var pkProp = primaryKey.Properties[0];
            var invokeMethod = typeof(QueryableOptimizedExtensions)
                .GetMethod(nameof(ToPagedListDeferredSingleKeyInternalAsync), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(typeof(T), pkProp.ClrType);

            return (Task<IPagedList<T>>)invokeMethod.Invoke(
                null,
                new object?[] { source, pkProp, parameters, countTotal, effectivePageSize, (int)skip, cancellationToken })!;
        }

        return ToPagedListDeferredCompositeKeyAsync(source, primaryKey.Properties, parameters, countTotal, effectivePageSize, (int)skip, cancellationToken);
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF Core deferred key pagination constructs EF.Property expressions dynamically when IsAotCompatible is false.")]
    private static Task<IPagedList<T>> ToPagedListDeferredSingleKeyInternalAsync<T, TKey>(
        IQueryable<T> source,
        IProperty pkProp,
        PaginationParameters parameters,
        bool countTotal,
        int effectivePageSize,
        int skipAmount,
        CancellationToken cancellationToken)
        where TKey : notnull
    {
        var param = Expression.Parameter(typeof(T), "e");
        Expression body = pkProp.PropertyInfo != null
            ? Expression.Property(param, pkProp.PropertyInfo)
            : Expression.Call(typeof(EF), nameof(EF.Property), new[] { typeof(TKey) }, param, Expression.Constant(pkProp.Name));

        var keySelector = Expression.Lambda<Func<T, TKey>>(body, param);
        return ExecuteDeferredSingleKeyAsync(source, keySelector, parameters, countTotal, effectivePageSize, skipAmount, cancellationToken);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Entity CLR types registered in EF Core DbContext IModel preserve primary key metadata at runtime.")]
    private static IEntityType? FindEntityTypeSafe(IModel? model, Type clrType)
    {
        return model?.FindEntityType(clrType);
    }

    private static IEntityType? FindEntityTypeFromExpression(Expression expression, Type clrType)
    {
        Expression? current = expression;
        while (current is MethodCallExpression call && call.Arguments.Count > 0)
        {
            current = call.Arguments[0];
        }

        if (current is Microsoft.EntityFrameworkCore.Query.EntityQueryRootExpression root &&
            root.EntityType.ClrType == clrType)
        {
            return root.EntityType;
        }

        return null;
    }

    /// <summary>
    /// Materializes the query into a <see cref="PagedList{T}"/> using the deferred join pattern.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <typeparam name="TKey">The type of the primary key.</typeparam>
    /// <param name="source">The queryable to paginate.</param>
    /// <param name="keySelector">An expression selecting the primary key of the entity.</param>
    /// <param name="parameters">The pagination parameters defining page and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">The maximum allowed page size.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <param name="deferredMaxPageSize">The threshold above which deferred pagination falls back to standard offset pagination.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    public static Task<IPagedList<T>> ToPagedListDeferredAsync<T, TKey>(
        this IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        CancellationToken cancellationToken = default,
        int deferredMaxPageSize = 50)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);

        var effectivePageSize = maxPageSize.HasValue
            ? Math.Min(parameters.PageSize, maxPageSize.Value)
            : parameters.PageSize;

        // The deferred join pattern with `WHERE IN` degrades performance for large pages
        // due to database limits (e.g. 65535 params in PostgreSQL) and index scan degenerating to table scans.
        if (effectivePageSize > deferredMaxPageSize)
        {
            return source.ToPagedListAsync(parameters, countTotal, maxPageSize, cancellationToken: cancellationToken);
        }

        long skip = ((long)parameters.Page - 1L) * effectivePageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }

        return ExecuteDeferredSingleKeyAsync(source, keySelector, parameters, countTotal, effectivePageSize, (int)skip, cancellationToken);
    }

    private static async Task<IPagedList<T>> ExecuteDeferredSingleKeyAsync<T, TKey>(
        IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        PaginationParameters parameters,
        bool countTotal,
        int effectivePageSize,
        int skipAmount,
        CancellationToken cancellationToken)
        where TKey : notnull
    {
        if (countTotal)
        {
            var count = await source.LongCountAsync(cancellationToken).ConfigureAwait(false);
            if (count == 0) return new PagedList<T>([], 0, parameters.Page, effectivePageSize);

            var pagedKeys = await source
                .Select(keySelector)
                .Skip(skipAmount)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (pagedKeys.Count == 0) return new PagedList<T>([], count, parameters.Page, effectivePageSize);

            var items = await FetchEntitiesByKeysAsync(source, keySelector, pagedKeys, cancellationToken).ConfigureAwait(false);
            return new PagedList<T>(items, count, parameters.Page, effectivePageSize);
        }
        else
        {
            int takeCount = effectivePageSize == int.MaxValue ? int.MaxValue : effectivePageSize + 1;
            var pagedKeys = await source
                .Select(keySelector)
                .Skip(skipAmount)
                .Take(takeCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (pagedKeys.Count == 0) return new PagedList<T>([], null, parameters.Page, effectivePageSize, false);

            var hasNextPage = pagedKeys.Count > effectivePageSize;
            if (hasNextPage) pagedKeys.RemoveAt(effectivePageSize);

            var items = await FetchEntitiesByKeysAsync(source, keySelector, pagedKeys, cancellationToken).ConfigureAwait(false);
            return new PagedList<T>(items, null, parameters.Page, effectivePageSize, hasNextPage);
        }
    }

    private sealed class KeysClosure<TKey>
    {
        public readonly List<TKey> Keys;
        public KeysClosure(List<TKey> keys) => Keys = keys;
    }

    private sealed class KeyValueBox<TValue>
    {
        public readonly TValue Value;
        public KeyValueBox(TValue value) => Value = value;
    }

    private sealed class KeyedEntity<TEntity, TKey>
    {
        public TKey Key { get; set; } = default!;
        public TEntity Item { get; set; } = default!;
    }

    private sealed class EfPropertyDetectorVisitor : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.DeclaringType == typeof(EF) && node.Method.Name == nameof(EF.Property))
            {
                Found = true;
                return node;
            }
            return base.VisitMethodCall(node);
        }
    }

    private static bool UsesEfProperty(Expression expression)
    {
        var visitor = new EfPropertyDetectorVisitor();
        visitor.Visit(expression);
        return visitor.Found;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF Core deferred key pagination invokes Enumerable.Contains<TKey> dynamically when IsAotCompatible is false.")]
    private static async Task<List<T>> FetchEntitiesByKeysAsync<T, TKey>(
        IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        List<TKey> pagedKeys,
        CancellationToken cancellationToken)
        where TKey : notnull
    {
        var closure = new KeysClosure<TKey>(pagedKeys);
        var keysMember = Expression.Field(Expression.Constant(closure), typeof(KeysClosure<TKey>).GetField(nameof(KeysClosure<TKey>.Keys))!);
        var containsBody = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(TKey)], keysMember, keySelector.Body);
        var containsLambda = Expression.Lambda<Func<T, bool>>(containsBody, keySelector.Parameters);

        // Fetch matching entities. SQL's WHERE id IN (...) does NOT guarantee return order matches
        // the input key order, so we re-order in memory strictly preserving the pagedKeys sequence.
        var keyToItems = new Dictionary<TKey, Queue<T>>(pagedKeys.Count);
        if (UsesEfProperty(keySelector.Body))
        {
            var rowParam = keySelector.Parameters[0];
            var keyedType = typeof(KeyedEntity<T, TKey>);
            var selectKeyed = Expression.Lambda<Func<T, KeyedEntity<T, TKey>>>(
                Expression.MemberInit(
                    Expression.New(keyedType),
                    Expression.Bind(keyedType.GetProperty(nameof(KeyedEntity<T, TKey>.Key))!, keySelector.Body),
                    Expression.Bind(keyedType.GetProperty(nameof(KeyedEntity<T, TKey>.Item))!, rowParam)),
                rowParam);

            var keyedRows = await source.Where(containsLambda).Select(selectKeyed).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var row in keyedRows)
            {
                if (row.Key is not null)
                {
                    if (!keyToItems.TryGetValue(row.Key, out var queue))
                    {
                        queue = new Queue<T>(1);
                        keyToItems[row.Key] = queue;
                    }
                    queue.Enqueue(row.Item);
                }
            }
        }
        else
        {
            var unordered = await source.Where(containsLambda).ToListAsync(cancellationToken).ConfigureAwait(false);
            var compiledKey = PaginationExpressionCache.GetOrCompile(keySelector);
            foreach (var item in unordered)
            {
                var key = compiledKey(item);
                if (key is not null)
                {
                    if (!keyToItems.TryGetValue(key, out var queue))
                    {
                        queue = new Queue<T>(1);
                        keyToItems[key] = queue;
                    }
                    queue.Enqueue(item);
                }
            }
        }

        var ordered = new List<T>(pagedKeys.Count);
        foreach (var key in pagedKeys)
        {
            if (keyToItems.TryGetValue(key, out var queue) && queue.Count > 0)
            {
                ordered.Add(queue.Dequeue());
            }
        }

        return ordered;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Composite deferred key pagination constructs generic value boxes dynamically when IsAotCompatible is false.")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "KeyValueBox<T>.Value is explicitly preserved via reflection.")]
    private static async Task<IPagedList<T>> ToPagedListDeferredCompositeKeyAsync<T>(
        IQueryable<T> source,
        IReadOnlyList<IProperty> pkProperties,
        PaginationParameters parameters,
        bool countTotal,
        int effectivePageSize,
        int skipAmount,
        CancellationToken cancellationToken)
    {
        long? totalCount = null;
        if (countTotal)
        {
            totalCount = await source.LongCountAsync(cancellationToken).ConfigureAwait(false);
            if (totalCount == 0)
            {
                return new PagedList<T>([], 0, parameters.Page, effectivePageSize);
            }
        }

        var param = Expression.Parameter(typeof(T), "e");
        var keyProjType = typeof(CompositeKeyProjection);
        var bindings = new List<MemberBinding>(pkProperties.Count);
        bool hasShadowPk = false;
        for (int i = 0; i < pkProperties.Count; i++)
        {
            if (pkProperties[i].PropertyInfo == null)
            {
                hasShadowPk = true;
                break;
            }
        }

        var keyAccessors = hasShadowPk ? null : new Func<T, object?>[pkProperties.Count];

        for (int i = 0; i < pkProperties.Count; i++)
        {
            var pkProp = pkProperties[i];
            var slotProp = keyProjType.GetProperty("K" + (i + 1))!;
            Expression propExpr = BuildPkPropertyExpression(param, pkProp);
            var boxedExpr = Expression.Convert(propExpr, typeof(object));
            bindings.Add(Expression.Bind(slotProp, boxedExpr));

            if (!hasShadowPk)
            {
                var accessorLambda = Expression.Lambda<Func<T, object?>>(boxedExpr, param);
                keyAccessors![i] = PaginationExpressionCache.GetOrCompile(accessorLambda);
            }
        }

        var selectLambda = Expression.Lambda<Func<T, CompositeKeyProjection>>(
            Expression.MemberInit(Expression.New(keyProjType), bindings),
            param);

        int takeCount = countTotal
            ? effectivePageSize
            : (effectivePageSize == int.MaxValue ? int.MaxValue : effectivePageSize + 1);

        var pagedKeys = await source
            .Select(selectLambda)
            .Skip(skipAmount)
            .Take(takeCount)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pagedKeys.Count == 0)
        {
            return countTotal
                ? new PagedList<T>([], totalCount, parameters.Page, effectivePageSize)
                : new PagedList<T>([], null, parameters.Page, effectivePageSize, false);
        }

        bool hasNextPage = false;
        if (!countTotal)
        {
            hasNextPage = pagedKeys.Count > effectivePageSize;
            if (hasNextPage) pagedKeys.RemoveAt(effectivePageSize);
        }

        Expression? compositeOr = null;
        foreach (var keyRow in pagedKeys)
        {
            Expression? rowAnd = null;
            for (int i = 0; i < pkProperties.Count; i++)
            {
                var pkProp = pkProperties[i];
                var propExpr = BuildPkPropertyExpression(param, pkProp);
                var val = keyRow.GetSlot(i);
                var boxType = typeof(KeyValueBox<>).MakeGenericType(pkProp.ClrType);
                var box = Activator.CreateInstance(boxType, val);
                var boxField = Expression.Field(Expression.Constant(box, boxType), nameof(KeyValueBox<object>.Value));
                var eq = Expression.Equal(propExpr, boxField);
                rowAnd = rowAnd == null ? eq : Expression.AndAlso(rowAnd, eq);
            }
            compositeOr = compositeOr == null ? rowAnd! : Expression.OrElse(compositeOr, rowAnd!);
        }

        var filterLambda = Expression.Lambda<Func<T, bool>>(compositeOr!, param);
        var ordered = new List<T>(pagedKeys.Count);

        if (hasShadowPk)
        {
            var withItemType = typeof(CompositeKeyWithItem<T>);
            var withItemBindings = new List<MemberBinding>(bindings.Count + 1);
            withItemBindings.AddRange(bindings);
            withItemBindings.Add(Expression.Bind(withItemType.GetProperty(nameof(CompositeKeyWithItem<T>.Item))!, param));
            var selectWithItem = Expression.Lambda<Func<T, CompositeKeyWithItem<T>>>(
                Expression.MemberInit(Expression.New(withItemType), withItemBindings),
                param);

            var remainingRows = await source.Where(filterLambda).Select(selectWithItem).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var keyRow in pagedKeys)
            {
                for (int idx = 0; idx < remainingRows.Count; idx++)
                {
                    var candidate = remainingRows[idx];
                    bool match = true;
                    for (int k = 0; k < pkProperties.Count; k++)
                    {
                        if (!Equals(candidate.GetSlot(k), keyRow.GetSlot(k)))
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match)
                    {
                        ordered.Add(candidate.Item);
                        remainingRows.RemoveAt(idx);
                        break;
                    }
                }
            }
        }
        else
        {
            var remaining = await source.Where(filterLambda).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var keyRow in pagedKeys)
            {
                for (int idx = 0; idx < remaining.Count; idx++)
                {
                    var candidate = remaining[idx];
                    bool match = true;
                    for (int k = 0; k < pkProperties.Count; k++)
                    {
                        if (!Equals(keyAccessors![k](candidate), keyRow.GetSlot(k)))
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match)
                    {
                        ordered.Add(candidate);
                        remaining.RemoveAt(idx);
                        break;
                    }
                }
            }
        }

        return countTotal
            ? new PagedList<T>(ordered, totalCount, parameters.Page, effectivePageSize)
            : new PagedList<T>(ordered, null, parameters.Page, effectivePageSize, hasNextPage);
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF.Property<T> expression construction requires dynamic generic method binding when IsAotCompatible is false.")]
    private static Expression BuildPkPropertyExpression(ParameterExpression param, IProperty pkProp)
    {
        return pkProp.PropertyInfo != null
            ? Expression.Property(param, pkProp.PropertyInfo)
            : Expression.Call(typeof(EF), nameof(EF.Property), new[] { pkProp.ClrType }, param, Expression.Constant(pkProp.Name));
    }

    private class CompositeKeyProjection
    {
        public object? K1 { get; set; }
        public object? K2 { get; set; }
        public object? K3 { get; set; }
        public object? K4 { get; set; }
        public object? K5 { get; set; }
        public object? K6 { get; set; }
        public object? K7 { get; set; }
        public object? K8 { get; set; }
        public object? K9 { get; set; }
        public object? K10 { get; set; }
        public object? K11 { get; set; }
        public object? K12 { get; set; }
        public object? K13 { get; set; }
        public object? K14 { get; set; }
        public object? K15 { get; set; }
        public object? K16 { get; set; }

        public object? GetSlot(int index) => index switch
        {
            0 => K1,
            1 => K2,
            2 => K3,
            3 => K4,
            4 => K5,
            5 => K6,
            6 => K7,
            7 => K8,
            8 => K9,
            9 => K10,
            10 => K11,
            11 => K12,
            12 => K13,
            13 => K14,
            14 => K15,
            15 => K16,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    private sealed class CompositeKeyWithItem<TEntity> : CompositeKeyProjection
    {
        public TEntity Item { get; set; } = default!;
    }
}



