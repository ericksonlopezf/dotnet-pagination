// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Internal;

/// <summary>
/// Internal engine for building filter predicates.
/// </summary>
internal static partial class FilterPredicateBuilder
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> _filterableTypeCache = new();

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-zA-Z0-9_]+$")]
    private static partial System.Text.RegularExpressions.Regex SafeFieldRegex();

    /// <summary>
    /// Clears the filterable type cache. Invoked automatically during Hot Reload (.NET 6+).
    /// </summary>
    public static void ClearCache(Type[]? updatedTypes)
    {
        _filterableTypeCache.Clear();
        PaginationExpressionCache.Filters.Clear();
    }

    /// <summary>
    /// Builds a LINQ expression representing a filtering predicate based on the specified filter clause.
    /// </summary>
    [RequiresUnreferencedCode("FilterExpression uses reflection to locate properties, which is incompatible with trimming.")]
    [RequiresDynamicCode("FilterExpression uses MakeGenericType and MakeGenericMethod, which is incompatible with Native AOT.")]
    public static Expression? Build<T>(
        ParameterExpression param,
        FilterClause clause,
        FilterUnknownFieldBehavior unknownFieldBehavior,
        bool bypassFilterableCheck = false,
        int maxPropertyDepth = 3,
        IFilterOperatorProvider<T>? customOperatorProvider = null)
    {
        var parts = clause.FieldName.Split('.');
        if (parts.Length > maxPropertyDepth)
        {
            throw new InvalidOperationException($"Filter field '{clause.FieldName}' exceeds the maximum allowed nesting depth of {maxPropertyDepth}. Configure PaginationCoreOptions.MaxPropertyDepth to increase the limit.");
        }

        Expression propExpr = param;
        Type currentType = typeof(T);
        PropertyInfo? property = null;

        bool rootHasAnyFilterable = _filterableTypeCache.GetOrAdd(typeof(T), static t =>
            Array.Exists(t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy),
                static p => Attribute.IsDefined(p, typeof(FilterableAttribute), true)));

        bool currentTypeHasAnyFilterable = rootHasAnyFilterable;

        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part))
            {
                throw new ArgumentException("Filter field contains an empty segment.");
            }

            if (!SafeFieldRegex().IsMatch(part))
            {
                throw new ArgumentException($"Invalid characters in filter segment: '{part}'. Only alphanumeric and underscore are allowed.");
            }

            if (part.Length > 100)
            {
                throw new InvalidOperationException($"Filter field segment '{part}' exceeds maximum length of 100 characters.");
            }
        }

        if (!bypassFilterableCheck && parts.Length > 1 && !rootHasAnyFilterable)
        {
            throw new InvalidOperationException($"Nested property filtering on '{clause.FieldName}' is not permitted because type '{typeof(T).Name}' does not define any [Filterable] properties.");
        }

        foreach (var part in parts)
        {
            property = currentType.GetProperty(
                part,
                BindingFlags.Public | BindingFlags.Instance);

            if (property is null)
            {
                property = currentType.GetProperty(
                    part,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            }

            if (property is null)
            {
                var allProps = currentType.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                foreach (var p in allProps)
                {
                    var filterableAttr = Attribute.GetCustomAttribute(p, typeof(FilterableAttribute), true) as FilterableAttribute;
                    if (filterableAttr?.Name is not null && string.Equals(filterableAttr.Name, part, StringComparison.OrdinalIgnoreCase))
                    {
                        property = p;
                        break;
                    }
                }
            }

            if (property is null) break;

            if (!bypassFilterableCheck && currentTypeHasAnyFilterable && !Attribute.IsDefined(property, typeof(FilterableAttribute), true))
            {
                if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
                {
                    throw new ArgumentException($"Property '{part}' in path '{clause.FieldName}' is not allowed to be filtered. It must be marked with [Filterable].");
                }
                return null;
            }

            propExpr = Expression.Property(propExpr, property);
            currentType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

            currentTypeHasAnyFilterable = _filterableTypeCache.GetOrAdd(currentType, static t =>
                Array.Exists(t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy),
                    static p => Attribute.IsDefined(p, typeof(FilterableAttribute), true)));
        }

        if (property is null)
        {
            if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
            {
                throw new ArgumentException($"Property '{clause.FieldName}' not found or could not be resolved from type '{typeof(T).Name}'.");
            }
            return null;
        }

        if (clause.Op == FilterOp.Custom)
        {
            if (customOperatorProvider is not null && clause.CustomOp is not null &&
                customOperatorProvider.Operators.TryGetValue(clause.CustomOp, out var handler))
            {
                var customResult = handler(propExpr, clause.Value);
                if (customResult is not null && clause.Negate)
                {
                    customResult = Expression.Not(customResult);
                }
                return customResult;
            }

            if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
            {
                throw new ArgumentException($"Unknown or unregistered custom operator '{clause.CustomOp}'.");
            }
            return null;
        }

        var propType = currentType;
        var isNullable = property.PropertyType != propType;
        var isReferenceType = !property.PropertyType.IsValueType;

        bool isNullToken = string.Equals(clause.Value, "null", StringComparison.OrdinalIgnoreCase);

        if (isNullToken && (isNullable || isReferenceType))
        {
            if (clause.Op is not (FilterOp.Equal or FilterOp.NotEqual))
            {
                if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
                {
                    throw new ArgumentException($"Cannot use operator '{clause.Op}' with null value on property '{clause.FieldName}'.");
                }
                return null;
            }

            var constNull = Expression.Constant(null, property.PropertyType);
            Expression nullResult = clause.Op == FilterOp.Equal
                ? Expression.Equal(propExpr, constNull)
                : Expression.NotEqual(propExpr, constNull);

            if (clause.Negate) nullResult = Expression.Not(nullResult);
            return nullResult;
        }

        if (clause.Op is FilterOp.Contains or FilterOp.StartsWith or FilterOp.EndsWith)
        {
            if (propType != typeof(string)) return null;
            var constant = Expression.Constant(clause.Value, typeof(string));
            var methodName = clause.Op switch
            {
                FilterOp.Contains => nameof(string.Contains),
                FilterOp.StartsWith => nameof(string.StartsWith),
                _ => nameof(string.EndsWith)
            };
            var method = typeof(string).GetMethod(methodName, [typeof(string)])!;
            Expression callExpr = Expression.Call(propExpr, method, constant);
            Expression stringResult = Expression.AndAlso(
                Expression.NotEqual(propExpr, Expression.Constant(null, typeof(string))),
                callExpr);
            if (clause.Negate) stringResult = Expression.Not(stringResult);
            return stringResult;
        }

        if (!ValueCoercer.TryCoerce(clause.Value, propType, out var coerced))
        {
            if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
            {
                throw new ArgumentException($"Value '{clause.Value}' is not valid for property '{clause.FieldName}' of type '{propType.Name}'.");
            }
            return null;
        }

        var constExpr = Expression.Constant(coerced, isNullable
            ? typeof(Nullable<>).MakeGenericType(propType)
            : propType);

        Expression result = clause.Op switch
        {
            FilterOp.Equal => Expression.Equal(propExpr, constExpr),
            FilterOp.NotEqual => Expression.NotEqual(propExpr, constExpr),
            FilterOp.GreaterThan => Expression.GreaterThan(propExpr, constExpr),
            FilterOp.LessThan => Expression.LessThan(propExpr, constExpr),
            FilterOp.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propExpr, constExpr),
            FilterOp.LessThanOrEqual => Expression.LessThanOrEqual(propExpr, constExpr),
            _ => throw new InvalidOperationException($"Unsupported filter operator '{clause.Op}'.")
        };

        if (clause.Negate)
        {
            result = Expression.Not(result);
        }

        return result;
    }
}
