// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides a fluent builder for constructing multi-column keyset pagination queries on MongoDB <see cref="IQueryable{T}"/>
/// with FNV-1a schema fingerprinting, bidirectional <c>Before</c>/<c>Last</c> inversion, and tenant isolation parity.
/// </summary>
/// <typeparam name="T">The entity or document type.</typeparam>
public sealed class MongoKeysetBuilder<T>
{
    private const int MaxKeysetColumns = 16;
    private const string ToStringMethodName = nameof(object.ToString);
    private static readonly Action<ILogger, Exception?> LogLegacyV1MongoCursor =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(1, nameof(MongoKeysetBuilder<T>)),
            "A legacy v1 MongoDB keyset cursor was parsed. Consider migrating all consumers to v2 cursors.");
    private static readonly Action<ILogger, Exception?> LogLegacyUnprefixedMongoCursor =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(2, nameof(MongoKeysetBuilder<T>)),
            "A legacy unprefixed MongoDB keyset cursor was parsed. Consider migrating all consumers to v2 cursors.");

    private readonly IQueryable<T> _source;
    private readonly IReadOnlyList<KeysetColumn> _columns;
    private readonly CursorPaginationParameters _parameters;
    private readonly int _defaultPageSize;
    private readonly ICursorEncoder _cursorEncoder;
    private readonly bool _acceptLegacyCursors;
    private readonly string? _tenantId;

    private MongoKeysetBuilder(
        IQueryable<T> source,
        CursorPaginationParameters parameters,
        int defaultPageSize,
        ICursorEncoder? cursorEncoder,
        IReadOnlyList<KeysetColumn> columns,
        bool acceptLegacyCursors,
        string? tenantId = null)
    {
        _source = source;
        _parameters = parameters;
        _defaultPageSize = defaultPageSize;
        _cursorEncoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        _columns = columns;
        _acceptLegacyCursors = string.IsNullOrEmpty(tenantId) && acceptLegacyCursors;
        _tenantId = tenantId;
    }

    internal MongoKeysetBuilder(
        IQueryable<T> source,
        CursorPaginationParameters parameters,
        int defaultPageSize,
        ICursorEncoder? cursorEncoder,
        bool acceptLegacyCursors = false,
        string? tenantId = null)
        : this(source, parameters, defaultPageSize, cursorEncoder, Array.Empty<KeysetColumn>(), acceptLegacyCursors, tenantId)
    {
    }

    /// <summary>
    /// Binds the keyset pagination query to a specific tenant identifier.
    /// The tenant identifier is included in the keyset schema fingerprint, and legacy v1 cursors
    /// are unconditionally forbidden when tenant isolation is active.
    /// </summary>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance scoped to the specified tenant.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is null or whitespace.</exception>
    public MongoKeysetBuilder<T> WithTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return new MongoKeysetBuilder<T>(_source, _parameters, _defaultPageSize, _cursorEncoder, _columns, acceptLegacyCursors: false, tenantId);
    }

    /// <summary>
    /// Adds a column to the keyset in ascending order.
    /// </summary>
    /// <typeparam name="TProp">The property type to sort by.</typeparam>
    /// <param name="selector">An expression specifying the property to sort by.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance containing the added column.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TProp"/> is nullable or the column cap is exceeded.</exception>
    public MongoKeysetBuilder<T> Ascending<TProp>(Expression<Func<T, TProp>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        EnsureColumnLimit();
        ValidateNotNullable(typeof(TProp), selector.Body is MemberExpression me ? me.Member.Name : "Property");
        var newColumns = AppendColumn(new KeysetColumn(selector, typeof(TProp), true));
        return new MongoKeysetBuilder<T>(_source, _parameters, _defaultPageSize, _cursorEncoder, newColumns, _acceptLegacyCursors, _tenantId);
    }

    /// <summary>
    /// Adds a column to the keyset in ascending order using a property name.
    /// </summary>
    /// <param name="propertyName">The name of the property to sort by.</param>
    /// <param name="allowedProperties">An optional whitelist of permitted property names.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance containing the added column.</returns>
    /// <remarks>
    /// Requires runtime reflection to locate the property by name and is incompatible with trimming and Native AOT. Use <see cref="Ascending{TProp}(Expression{Func{T, TProp}})"/> instead.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="propertyName"/> is invalid or not found on type <typeparamref name="T"/>.</exception>
    /// <exception cref="InvalidOperationException">The resolved property is nullable or the maximum column count is exceeded.</exception>
    [RequiresUnreferencedCode("Ascending uses reflection to find the property, which is incompatible with trimming.")]
    public MongoKeysetBuilder<T> Ascending(string propertyName, IEnumerable<string>? allowedProperties = null)
    {
        return AddDynamicColumn(propertyName, allowedProperties, isAscending: true);
    }

    /// <summary>
    /// Adds a column to the keyset in descending order.
    /// </summary>
    /// <typeparam name="TProp">The property type to sort by.</typeparam>
    /// <param name="selector">An expression specifying the property to sort by.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance containing the added column.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TProp"/> is nullable or the column cap is exceeded.</exception>
    public MongoKeysetBuilder<T> Descending<TProp>(Expression<Func<T, TProp>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        EnsureColumnLimit();
        ValidateNotNullable(typeof(TProp), selector.Body is MemberExpression me ? me.Member.Name : "Property");
        var newColumns = AppendColumn(new KeysetColumn(selector, typeof(TProp), false));
        return new MongoKeysetBuilder<T>(_source, _parameters, _defaultPageSize, _cursorEncoder, newColumns, _acceptLegacyCursors, _tenantId);
    }

    /// <summary>
    /// Adds a column to the keyset in descending order using a property name.
    /// </summary>
    /// <param name="propertyName">The name of the property to sort by.</param>
    /// <param name="allowedProperties">An optional whitelist of permitted property names.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance containing the added column.</returns>
    /// <remarks>
    /// Requires runtime reflection to locate the property by name and is incompatible with trimming and Native AOT. Use <see cref="Descending{TProp}(Expression{Func{T, TProp}})"/> instead.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="propertyName"/> is invalid or not found on type <typeparamref name="T"/>.</exception>
    /// <exception cref="InvalidOperationException">The resolved property is nullable or the maximum column count is exceeded.</exception>
    [RequiresUnreferencedCode("Descending uses reflection to find the property, which is incompatible with trimming.")]
    public MongoKeysetBuilder<T> Descending(string propertyName, IEnumerable<string>? allowedProperties = null)
    {
        return AddDynamicColumn(propertyName, allowedProperties, isAscending: false);
    }

    /// <summary>
    /// Applies dynamic sorting parameters to the keyset builder.
    /// </summary>
    /// <param name="parameters">The structured sort parameters.</param>
    /// <param name="allowedProperties">An optional whitelist of permitted property names.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance containing the parsed sort columns.</returns>
    /// <remarks>
    /// Requires runtime reflection to locate properties by name and is incompatible with trimming and Native AOT. Use <see cref="Ascending{TProp}(Expression{Func{T, TProp}})"/> or <see cref="Descending{TProp}(Expression{Func{T, TProp}})"/> instead.
    /// </remarks>
    /// <exception cref="ArgumentException">A specified property is invalid or not found on type <typeparamref name="T"/>.</exception>
    /// <exception cref="InvalidOperationException">A resolved property is nullable or the maximum column count is exceeded.</exception>
    [RequiresUnreferencedCode("SortBy uses reflection to find the property, which is incompatible with trimming.")]
    public MongoKeysetBuilder<T> SortBy(SortParameters parameters, IEnumerable<string>? allowedProperties = null)
    {
        if (!parameters.HasValue)
        {
            return this;
        }

        var parts = parameters.Value!.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var param = Expression.Parameter(typeof(T), "x");
        var newColumns = new List<KeysetColumn>(_columns);

        foreach (var p in parts)
        {
            var part = p.Trim();
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            if (newColumns.Count >= MaxKeysetColumns)
            {
                throw new InvalidOperationException($"Keyset pagination supports at most {MaxKeysetColumns} columns.");
            }

            var spaceIndex = part.LastIndexOf(' ');
            var colName = part;
            var isAscending = true;

            if (spaceIndex > 0)
            {
                var suffix = part.Substring(spaceIndex + 1);
                if (suffix.Equals("desc", StringComparison.OrdinalIgnoreCase))
                {
                    isAscending = false;
                }
                colName = part.Substring(0, spaceIndex).Trim();
            }

            SortParameters.ValidateColumnName(colName, allowedProperties);

            Expression prop = param;
            try
            {
                foreach (var segment in colName.Split('.'))
                {
                    prop = Expression.PropertyOrField(prop, segment);
                }
            }
            catch (ArgumentException)
            {
                throw new ArgumentException($"Property '{colName}' not found on type '{typeof(T).Name}'.");
            }

            var lambda = Expression.Lambda(prop, param);
            ValidateNotNullable(prop.Type, colName);
            newColumns.Add(new KeysetColumn(lambda, prop.Type, isAscending));
        }

        return new MongoKeysetBuilder<T>(_source, _parameters, _defaultPageSize, _cursorEncoder, newColumns.ToArray(), _acceptLegacyCursors, _tenantId);
    }

    /// <summary>
    /// Computes a deterministic 32-bit FNV-1a fingerprint for the keyset schema based on tenant, entity type, column names/types, and sort directions.
    /// </summary>
    /// <returns>An 8-character uppercase hexadecimal string uniquely identifying the keyset schema.</returns>
    public string GetKeysetSchemaFingerprint() => GetKeysetFingerprint();

    /// <summary>
    /// Materializes the query into an <see cref="ICursorPagedList{T}"/> using multi-column keyset pagination.
    /// </summary>
    /// <param name="factory">An optional factory used to instantiate the cursor paged list.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation containing the cursor paged list.</returns>
    /// <exception cref="InvalidOperationException">No keyset columns have been configured or the queryable provider is not MongoDB.Driver.</exception>
    /// <exception cref="InvalidPaginationCursorException">A cursor in the configured parameters is malformed, tampered, expired, or has mismatched key types.</exception>
    public async Task<ICursorPagedList<T>> ToCursorPagedListAsync(
        ICursorPagedListFactory? factory = null,
        CancellationToken cancellationToken = default)
    {
        if (_columns.Count == 0)
        {
            throw new InvalidOperationException("At least one column must be specified for keyset pagination.");
        }

        MongoCursorPaginationExtensions.EnsureMongoProvider(_source);

        factory ??= DefaultPagedListFactory.Instance;
        int pageSize = _parameters.GetPageSize(_defaultPageSize);
        bool isBackward = !_parameters.First.HasValue && (_parameters.Last.HasValue || !string.IsNullOrEmpty(_parameters.Before));

        var source = _source;
        var param = _columns[0].Selector.Parameters[0];

        object[]? cursorValues = isBackward
            ? await ParseCursorAsync(_parameters.Before, cancellationToken).ConfigureAwait(false)
            : await ParseCursorAsync(_parameters.After, cancellationToken).ConfigureAwait(false);

        if (cursorValues is not null)
        {
            var predicate = BuildCompositePredicate(param, cursorValues, lessThan: isBackward);
            source = source.Where(predicate);
        }

        source = ApplyOrdering(source, reverse: isBackward);

        int probeTake = pageSize < int.MaxValue ? pageSize + 1 : int.MaxValue;
        var items = await source.Take(probeTake).ToListAsync(cancellationToken).ConfigureAwait(false);

        bool hasMore = items.Count > pageSize;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        if (isBackward)
        {
            items.Reverse();
        }

        string? startCursor = items.Count > 0 ? EncodeCursor(items[0]) : null;
        string? endCursor = items.Count > 0 ? EncodeCursor(items[^1]) : null;

        bool hasPreviousPage = isBackward ? hasMore : cursorValues is not null;
        bool hasNextPage = isBackward ? cursorValues is not null : hasMore;

        return factory.CreateCursorPagedList(items, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    [RequiresUnreferencedCode("Dynamic keyset column resolution uses reflection, which is incompatible with trimming.")]
    private MongoKeysetBuilder<T> AddDynamicColumn(string propertyName, IEnumerable<string>? allowedProperties, bool isAscending)
    {
        EnsureColumnLimit();
        SortParameters.ValidateColumnName(propertyName, allowedProperties);

        var param = Expression.Parameter(typeof(T), "x");
        Expression prop;
        try
        {
            prop = param;
            foreach (var segment in propertyName.Split('.'))
            {
                prop = Expression.PropertyOrField(prop, segment);
            }
        }
        catch (ArgumentException)
        {
            throw new ArgumentException($"Property '{propertyName}' not found on type '{typeof(T).Name}'.");
        }

        var lambda = Expression.Lambda(prop, param);
        ValidateNotNullable(prop.Type, propertyName);
        var newColumns = AppendColumn(new KeysetColumn(lambda, prop.Type, isAscending));
        return new MongoKeysetBuilder<T>(_source, _parameters, _defaultPageSize, _cursorEncoder, newColumns, _acceptLegacyCursors, _tenantId);
    }

    private void EnsureColumnLimit()
    {
        if (_columns.Count >= MaxKeysetColumns)
        {
            throw new InvalidOperationException($"Keyset pagination supports at most {MaxKeysetColumns} columns.");
        }
    }

    private KeysetColumn[] AppendColumn(KeysetColumn column)
    {
        var newColumns = new KeysetColumn[_columns.Count + 1];
        for (int i = 0; i < _columns.Count; i++)
        {
            newColumns[i] = _columns[i];
        }
        newColumns[^1] = column;
        return newColumns;
    }

    private string GetKeysetFingerprint()
    {
        unchecked
        {
            const uint FnvOffset = 2166136261u;
            const uint FnvPrime = 16777619u;
            uint hash = FnvOffset;

            if (!string.IsNullOrEmpty(_tenantId))
            {
                foreach (char c in _tenantId)
                {
                    hash ^= (byte)c;
                    hash *= FnvPrime;
                }
            }

            var entityTypeName = typeof(T).ToString();
            foreach (char c in entityTypeName)
            {
                hash ^= (byte)c;
                hash *= FnvPrime;
            }

            foreach (var col in _columns)
            {
                var propName = col.Selector.Body is MemberExpression me ? me.Member.Name : string.Empty;
                foreach (char c in propName)
                {
                    hash ^= (byte)c;
                    hash *= FnvPrime;
                }

                var typeName = col.PropertyType.ToString();
                foreach (char c in typeName)
                {
                    hash ^= (byte)c;
                    hash *= FnvPrime;
                }

                hash ^= col.IsAscending ? (byte)0x01 : (byte)0x00;
                hash *= FnvPrime;
            }

            return hash.ToString("X8", CultureInfo.InvariantCulture);
        }
    }

    private string? EncodeCursor(T item)
    {
        var parts = new string[_columns.Count];
        for (int i = 0; i < _columns.Count; i++)
        {
            var strVal = _columns[i].StringAccessor.Invoke(item) ?? string.Empty;
            parts[i] = strVal.Replace("%", "%25", StringComparison.Ordinal).Replace("|", "%7C", StringComparison.Ordinal);
        }

        return _cursorEncoder.Encode("M|v2|" + GetKeysetFingerprint() + "|" + string.Join("|", parts));
    }

    private async ValueTask<object[]?> ParseCursorAsync(string? opaqueCursor, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(opaqueCursor))
        {
            return null;
        }

        if (opaqueCursor.Length > 4096)
        {
            throw new InvalidPaginationCursorException("Cursor exceeds maximum allowed length of 4096 characters.", opaqueCursor);
        }

        string? decoded = await _cursorEncoder.DecodeAsync(opaqueCursor, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(decoded))
        {
            return null;
        }

        if (decoded.Length > 4096)
        {
            throw new InvalidPaginationCursorException("Decoded cursor exceeds maximum allowed length of 4096 characters.", opaqueCursor);
        }

        if (decoded.StartsWith("S|", StringComparison.Ordinal))
        {
            throw new InvalidPaginationCursorException("Cursor format is invalid. Expected a multi-column keyset cursor, but received a single-column cursor.", opaqueCursor);
        }

        bool isV2 = false;
        if (decoded.StartsWith("M|v2|", StringComparison.Ordinal))
        {
            isV2 = true;
            decoded = decoded.Substring(5);
        }
        else if (decoded.StartsWith("M|", StringComparison.Ordinal))
        {
            if (!_acceptLegacyCursors || !string.IsNullOrEmpty(_tenantId))
            {
                throw new InvalidPaginationCursorException(
                    !string.IsNullOrEmpty(_tenantId)
                        ? "Legacy v1 cursors are unconditionally forbidden when tenant isolation (WithTenant) is active."
                        : "Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true to re-enable.",
                    opaqueCursor);
            }

            var v1Logger = PaginationDiagnostics.CreateLogger<MongoKeysetBuilder<T>>();
            if (v1Logger is not null)
            {
                LogLegacyV1MongoCursor(v1Logger, null);
            }
            PaginationDiagnostics.LegacyCursorCounter.Add(1);
            decoded = decoded.Substring(2);
        }
        else
        {
            if (!_acceptLegacyCursors || !string.IsNullOrEmpty(_tenantId))
            {
                throw new InvalidPaginationCursorException(
                    !string.IsNullOrEmpty(_tenantId)
                        ? "Legacy v1 cursors are unconditionally forbidden when tenant isolation (WithTenant) is active."
                        : "Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true to re-enable.",
                    opaqueCursor);
            }

            var unprefixedLogger = PaginationDiagnostics.CreateLogger<MongoKeysetBuilder<T>>();
            if (unprefixedLogger is not null)
            {
                LogLegacyUnprefixedMongoCursor(unprefixedLogger, null);
            }
            PaginationDiagnostics.LegacyCursorCounter.Add(1);
        }

        var parts = decoded.Split('|');
        int expectedParts = isV2 ? _columns.Count + 1 : _columns.Count;
        if (parts.Length != expectedParts)
        {
            throw new InvalidPaginationCursorException($"Cursor has {parts.Length} parts but keyset expects {expectedParts}.", opaqueCursor);
        }

        int valueOffset = 0;
        if (isV2)
        {
            var fingerprint = parts[0];
            if (!string.Equals(fingerprint, GetKeysetFingerprint(), StringComparison.Ordinal))
            {
                throw new InvalidPaginationCursorException("Cursor was generated for a different keyset and cannot be used here.", opaqueCursor);
            }
            valueOffset = 1;
        }

        var values = new object[_columns.Count];
        for (int i = 0; i < _columns.Count; i++)
        {
            var rawValue = parts[i + valueOffset].Replace("%7C", "|", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal);
            var targetType = _columns[i].PropertyType;
            if (targetType == typeof(ObjectId))
            {
                if (!ObjectId.TryParse(rawValue, out var oid))
                {
                    throw new InvalidPaginationCursorException($"Could not convert cursor part '{rawValue}' to ObjectId.", opaqueCursor);
                }
                values[i] = oid;
            }
            else if (ValueCoercer.TryCoerce(rawValue, targetType, out var result))
            {
                values[i] = result;
            }
            else
            {
                throw new InvalidPaginationCursorException($"Could not convert cursor part '{rawValue}' to {targetType.Name}.", opaqueCursor);
            }
        }

        return values;
    }

    private IQueryable<T> ApplyOrdering(IQueryable<T> query, bool reverse)
    {
        IOrderedQueryable<T>? ordered = null;
        for (int i = 0; i < _columns.Count; i++)
        {
            var col = _columns[i];
            var isAscending = reverse ? !col.IsAscending : col.IsAscending;

            string methodName = ordered is null
                ? (isAscending ? nameof(Queryable.OrderBy) : nameof(Queryable.OrderByDescending))
                : (isAscending ? nameof(Queryable.ThenBy) : nameof(Queryable.ThenByDescending));

            var expression = (ordered ?? query).Expression;
            ordered = (IOrderedQueryable<T>)query.Provider.CreateQuery<T>(Expression.Call(
                typeof(Queryable),
                methodName,
                new[] { typeof(T), col.PropertyType },
                expression,
                Expression.Quote(col.Selector)));
        }

        return ordered!;
    }

    private Expression<Func<T, bool>> BuildCompositePredicate(ParameterExpression param, object[] values, bool lessThan)
    {
        Expression? finalOr = null;
        Expression? equalityChain = null;

        for (int i = 0; i < _columns.Count; i++)
        {
            var col = _columns[i];
            var replacer = new MongoParameterReplacer(col.Selector.Parameters[0], param);
            var expr = replacer.Visit(col.Selector.Body);
            var val = values[i];
            var c = MongoCursorValueBox<object>.CreateDynamicExpression(val, expr.Type);
            bool wantLessThan = lessThan ? col.IsAscending : !col.IsAscending;
            Expression comp = BuildComparison(expr, c, wantLessThan);
            var clause = equalityChain is null ? comp : Expression.AndAlso(equalityChain, comp);
            finalOr = finalOr is null ? clause : Expression.OrElse(finalOr, clause);

            Expression eqLeft = expr;
            Expression eqRight = c;
            if (eqLeft.Type.IsEnum)
            {
                var underlying = Enum.GetUnderlyingType(eqLeft.Type);
                eqLeft = Expression.Convert(eqLeft, underlying);
                eqRight = Expression.Convert(eqRight, underlying);
            }
            var eq = Expression.Equal(eqLeft, eqRight);
            equalityChain = equalityChain is null ? eq : Expression.AndAlso(equalityChain, eq);
        }

        return Expression.Lambda<Func<T, bool>>(finalOr!, param);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "MongoKeysetBuilder requires dynamic LINQ expression construction.")]
    private static BinaryExpression BuildComparison(Expression left, Expression right, bool lessThan)
    {
        if (left.Type == typeof(string))
        {
            var compareMethod = typeof(string).GetMethod("CompareTo", new[] { typeof(string) })!;
            var call = Expression.Call(left, compareMethod, right);
            var zero = Expression.Constant(0);
            return lessThan ? Expression.LessThan(call, zero) : Expression.GreaterThan(call, zero);
        }

        if (left.Type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(left.Type);
            var convLeft = Expression.Convert(left, underlying);
            var convRight = Expression.Convert(right, underlying);
            return lessThan ? Expression.LessThan(convLeft, convRight) : Expression.GreaterThan(convLeft, convRight);
        }

        try
        {
            return lessThan ? Expression.LessThan(left, right) : Expression.GreaterThan(left, right);
        }
        catch (InvalidOperationException)
        {
            var comparableMethod = left.Type.GetMethod("CompareTo", new[] { left.Type })!;
            var call = Expression.Call(left, comparableMethod, right);
            var zero = Expression.Constant(0);
            return lessThan ? Expression.LessThan(call, zero) : Expression.GreaterThan(call, zero);
        }
    }

    private sealed class KeysetColumn
    {
        public LambdaExpression Selector { get; }
        public Type PropertyType { get; }
        public bool IsAscending { get; }
        public Func<T, string?> StringAccessor { get; }

        public KeysetColumn(LambdaExpression selector, Type propertyType, bool isAscending)
        {
            Selector = selector;
            PropertyType = propertyType;
            IsAscending = isAscending;
            StringAccessor = CompileStringAccessor(selector, propertyType);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "ToString and IFormatProvider are preserved for cursor key types.")]
        private static Func<T, string?> CompileStringAccessor(LambdaExpression selector, Type propertyType)
        {
            var param = selector.Parameters[0];
            Expression body = selector.Body;

            if (propertyType != typeof(string))
            {
                var toStringFormatMethod = propertyType.GetMethod(ToStringMethodName, new[] { typeof(string), typeof(IFormatProvider) });
                if (toStringFormatMethod is not null)
                {
                    string? format = null;
                    if (propertyType == typeof(DateTime) || propertyType == typeof(DateTimeOffset))
                    {
                        format = "O";
                    }
                    else if (propertyType == typeof(double) || propertyType == typeof(float))
                    {
                        format = "R";
                    }

                    body = Expression.Call(
                        body,
                        toStringFormatMethod,
                        Expression.Constant(format, typeof(string)),
                        Expression.Constant(CultureInfo.InvariantCulture, typeof(IFormatProvider)));
                }
                else
                {
                    var toStringProviderMethod = propertyType.GetMethod(ToStringMethodName, new[] { typeof(IFormatProvider) });
                    if (toStringProviderMethod is not null)
                    {
                        body = Expression.Call(
                            body,
                            toStringProviderMethod,
                            Expression.Constant(CultureInfo.InvariantCulture, typeof(IFormatProvider)));
                    }
                    else
                    {
                        var toStringMethod = typeof(object).GetMethod(ToStringMethodName, Type.EmptyTypes)!;
                        body = Expression.Call(Expression.Convert(body, typeof(object)), toStringMethod);
                    }
                }
            }

            if (!propertyType.IsValueType || Nullable.GetUnderlyingType(propertyType) is not null)
            {
                var nullCheck = Expression.Equal(selector.Body, Expression.Constant(null, propertyType));
                body = Expression.Condition(nullCheck, Expression.Constant(string.Empty), body);
            }

            var stringSelector = Expression.Lambda<Func<T, string?>>(body, param);
            return PaginationExpressionCache.GetOrCompile(stringSelector);
        }
    }

    private static void ValidateNotNullable(Type type, string name)
    {
        if (Nullable.GetUnderlyingType(type) is not null)
        {
            throw new InvalidOperationException(
                $"Keyset pagination on nullable property '{name}' is not supported because sorting with NULLs yields non-deterministic or lost rows.");
        }
    }
}
