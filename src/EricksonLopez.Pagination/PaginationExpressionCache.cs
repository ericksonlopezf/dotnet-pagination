// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace EricksonLopez.Pagination;

/// <summary>
/// Thread-safe, bounded cache for compiled <see cref="Expression{TDelegate}"/> delegates,
/// keyed by a structural string representation of the expression tree.
/// </summary>
internal static class PaginationExpressionCache
{
    internal readonly struct FilterCacheKey : IEquatable<FilterCacheKey>
    {
        public Type EntityType { get; }
        public string RawValue { get; }
        public FilterUnknownFieldBehavior UnknownFieldBehavior { get; }
        public int MaxComplexity { get; }
        public int MaxFilterValueLength { get; }
        public int MaxPropertyDepth { get; }
        public FrozenSet<string>? AllowedProperties { get; }
        private readonly int _hash;

        public FilterCacheKey(
            Type entityType,
            string rawValue,
            FilterUnknownFieldBehavior unknownFieldBehavior,
            int maxComplexity,
            IEnumerable<string>? allowedProperties,
            int maxFilterValueLength,
            int maxPropertyDepth)
        {
            EntityType = entityType;
            RawValue = rawValue ?? string.Empty;
            UnknownFieldBehavior = unknownFieldBehavior;
            MaxComplexity = maxComplexity;
            MaxFilterValueLength = maxFilterValueLength;
            MaxPropertyDepth = maxPropertyDepth;
            AllowedProperties = allowedProperties?
                .Where(static prop => prop is not null)
                .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

            var hash = new HashCode();
            hash.Add(EntityType.TypeHandle.Value);
            hash.Add(RawValue);
            hash.Add(UnknownFieldBehavior);
            hash.Add(MaxComplexity);
            hash.Add(MaxFilterValueLength);
            hash.Add(MaxPropertyDepth);

            if (AllowedProperties is not null)
            {
                // Order-independent hash code sum
                int propsHash = 0;
                foreach (var prop in AllowedProperties)
                {
                    propsHash = unchecked(propsHash + StringComparer.OrdinalIgnoreCase.GetHashCode(prop));
                }
                hash.Add(propsHash);
            }
            _hash = hash.ToHashCode();
        }

        public bool Equals(FilterCacheKey other)
        {
            if (EntityType != other.EntityType ||
                MaxComplexity != other.MaxComplexity ||
                MaxFilterValueLength != other.MaxFilterValueLength ||
                MaxPropertyDepth != other.MaxPropertyDepth ||
                UnknownFieldBehavior != other.UnknownFieldBehavior ||
                !string.Equals(RawValue, other.RawValue, StringComparison.Ordinal))
            {
                return false;
            }

            if (AllowedProperties is null && other.AllowedProperties is null) return true;
            if (AllowedProperties is null || other.AllowedProperties is null) return false;

            return AllowedProperties.SetEquals(other.AllowedProperties);
        }

        public override bool Equals(object? obj) => obj is FilterCacheKey other && Equals(other);

        public override int GetHashCode() => _hash;
    }

    internal readonly struct SortCacheKey : IEquatable<SortCacheKey>
    {
        public Type EntityType { get; }
        public string ColumnName { get; }

        public SortCacheKey(Type entityType, string columnName)
        {
            EntityType = entityType;
            ColumnName = columnName;
        }

        public bool Equals(SortCacheKey other) =>
            EntityType == other.EntityType &&
            string.Equals(ColumnName, other.ColumnName, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is SortCacheKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(EntityType.TypeHandle.Value, ColumnName);
    }

    internal readonly struct DelegateCacheKey : IEquatable<DelegateCacheKey>
    {
        public Type InputType { get; }
        public Type OutputType { get; }
        public MemberInfo? Member { get; }
        public string? FallbackString { get; }

        public DelegateCacheKey(Type inputType, Type outputType, LambdaExpression expr)
        {
            InputType = inputType;
            OutputType = outputType;
            if (expr.Body is MemberExpression me)
            {
                Member = me.Member;
                FallbackString = null;
            }
            else if (expr.Body is UnaryExpression ue && ue.Operand is MemberExpression ume)
            {
                Member = ume.Member;
                FallbackString = null;
            }
            else
            {
                Member = null;
                FallbackString = expr.ToString();
            }
        }

        public bool Equals(DelegateCacheKey other) =>
            InputType == other.InputType &&
            OutputType == other.OutputType &&
            Member == other.Member &&
            string.Equals(FallbackString, other.FallbackString, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is DelegateCacheKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(InputType.TypeHandle.Value, OutputType.TypeHandle.Value, Member, FallbackString);
    }

    private static readonly Internal.ConcurrentFifoCache<DelegateCacheKey, object> _delegatesCache = new(512);
    private static readonly Internal.ConcurrentFifoCache<FilterCacheKey, object> _filtersCache = new(2048);
    private static readonly Internal.ConcurrentFifoCache<SortCacheKey, LambdaExpression> _sortLambdasCache = new(512);
    private static readonly ConcurrentDictionary<Type, MethodInfo> _compareToMethods = new();

    /// <summary>
    /// Cache for dynamically compiled filter expressions.
    /// </summary>
    internal static Internal.ConcurrentFifoCache<FilterCacheKey, object> Filters => _filtersCache;

    /// <summary>
    /// Cache for dynamic sorting lambda expressions.
    /// </summary>
    internal static Internal.ConcurrentFifoCache<SortCacheKey, LambdaExpression> SortLambdas => _sortLambdasCache;

    /// <summary>
    /// Clears all cached expressions. Useful for testing or memory pressure scenarios.
    /// </summary>
    internal static void Clear()
    {
        _delegatesCache.Clear();
        _filtersCache.Clear();
        _sortLambdasCache.Clear();
        _compareToMethods.Clear();
    }

    [return: MaybeNull]
    internal static MethodInfo GetCompareToMethod<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TKey>()
        => _compareToMethods.GetOrAdd(typeof(TKey), static _ => typeof(IComparable<TKey>).GetMethod("CompareTo")!);

    internal static Func<T, TKey> GetOrCompile<T, TKey>(Expression<Func<T, TKey>> expression)
    {
        var key = new DelegateCacheKey(typeof(T), typeof(TKey), expression);

        if (key.FallbackString is not null)
        {
            var visitor = new ClosureDetector();
            visitor.Visit(expression);
            if (visitor.HasClosure)
            {
                return expression.Compile();
            }
        }

        var compiled = _delegatesCache.GetOrAdd(key, _ => expression.Compile());
        return (Func<T, TKey>)compiled!;
    }

    /// <summary>
    /// Visits expressions to determine if they contain closures (references to local variables).
    /// </summary>
    internal sealed class ClosureDetector : ExpressionVisitor
    {
        internal bool HasClosure { get; private set; }

        [return: NotNullIfNotNull(nameof(node))]
        public override Expression? Visit(Expression? node)
        {
            if (HasClosure) return node;
            return base.Visit(node);
        }

        protected override Expression VisitConstant(ConstantExpression node)
        {
            if (node.Value is not null)
            {
                var type = node.Value.GetType();
                if (!IsSafeConstant(type))
                {
                    HasClosure = true;
                }
            }
            return base.VisitConstant(node);
        }

        private static bool IsSafeConstant(Type type)
        {
            return type.IsPrimitive ||
                   type.IsEnum ||
                   type == typeof(string) ||
                   type == typeof(decimal) ||
                   type == typeof(Guid) ||
                   type == typeof(DateTime) ||
                   type == typeof(DateTimeOffset) ||
                   type == typeof(TimeSpan) ||
                   type == typeof(DateOnly) ||
                   type == typeof(TimeOnly);
        }
    }
}
