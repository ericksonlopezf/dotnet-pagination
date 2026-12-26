// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Text;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Dapper;

/// <summary>
/// Provides a fluent builder for generating SQL queries tailored for cursor-based keyset pagination.
/// </summary>
public sealed partial class CursorSqlBuilder
{
    private string _select = "*";
    private string _from = string.Empty;
    private string? _where;
    private readonly List<(string Column, SortDirection Direction)> _orderBy = new();
    private string _cursorParameterName = "@Cursor";
    private string _limitParameterName = "@__Pagination_Limit__";
    private DatabaseDialect _dialect = DatabaseDialect.PostgreSql;
    private bool _hasCustomParameters;



    /// <summary>
    /// Gets the number of ORDER BY columns configured in the builder.
    /// </summary>
    internal int OrderByCount => _orderBy.Count;

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*(\.[a-zA-Z_][a-zA-Z0-9_]*)*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ValidTableNameRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"^(\*|[a-zA-Z_][a-zA-Z0-9_]*\.\*|[a-zA-Z_][a-zA-Z0-9_]*(\.[a-zA-Z_][a-zA-Z0-9_]*)*(\s+AS\s+[a-zA-Z_][a-zA-Z0-9_]*)?)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ValidSelectColumnRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(UNION|INTERSECT|EXCEPT|DROP|ALTER|TRUNCATE|EXEC|EXECUTE|INSERT|UPDATE|DELETE|CREATE|GRANT|REVOKE|MERGE|SHUTDOWN|WAITFOR|INTO)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ForbiddenWhereKeywordRegex();

    internal static void ValidateTableName(string table)
    {
        if (string.IsNullOrWhiteSpace(table))
        {
            throw new ArgumentException("Table name cannot be null or whitespace.", nameof(table));
        }

        if (table.Length > 200)
        {
            throw new ArgumentException("Table name too long.", nameof(table));
        }

        if (!ValidTableNameRegex().IsMatch(table))
        {
            throw new ArgumentException($"Invalid characters in table name: '{table}'. Table names must be valid SQL identifiers.", nameof(table));
        }
    }

    internal static void ValidateSelectColumns(string columns)
    {
        if (string.IsNullOrWhiteSpace(columns))
        {
            throw new ArgumentException("Select column list cannot be null or whitespace.", nameof(columns));
        }

        if (columns.Length > 2000)
        {
            throw new ArgumentException("Select column list too long.", nameof(columns));
        }

        var parts = columns.Split(',');
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            if (part.Length == 0 || !ValidSelectColumnRegex().IsMatch(part))
            {
                throw new ArgumentException($"Invalid column projection in SELECT list: '{part}'.", nameof(columns));
            }
        }
    }

    internal static void ValidateWhereCondition(string condition, DatabaseDialect dialect = DatabaseDialect.PostgreSql)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            throw new ArgumentException("WHERE condition cannot be null or whitespace.", nameof(condition));
        }

        if (condition.Length > 4000)
        {
            throw new ArgumentException("WHERE condition too long.", nameof(condition));
        }

        if (condition.Contains('\0'))
        {
            throw new ArgumentException("WHERE condition contains NUL character.", nameof(condition));
        }

        var outsideQuotes = new StringBuilder(condition.Length);
        bool inSingleQuote = false;
        int parenDepth = 0;

        for (int i = 0; i < condition.Length; i++)
        {
            char c = condition[i];
            if (c == '\'')
            {
                if (inSingleQuote && i + 1 < condition.Length && condition[i + 1] == '\'')
                {
                    i++;
                    continue;
                }
                inSingleQuote = !inSingleQuote;
                outsideQuotes.Append(' ');
                continue;
            }

            if (inSingleQuote)
            {
                if (c == '\\')
                {
                    throw new ArgumentException(
                        "Backslash escapes inside string literals are not permitted in WHERE conditions.",
                        nameof(condition));
                }

                continue;
            }

            if (c == '$')
            {
                int scanIndex = i;
                if (SqlStatementAnalyzer.TrySkipDollarQuotedString(condition, ref scanIndex, out bool isTerminated))
                {
                    if (dialect != DatabaseDialect.PostgreSql)
                    {
                        throw new ArgumentException(
                            $"Dollar-quoted string literals are only supported for PostgreSQL dialect, not '{dialect}'.",
                            nameof(condition));
                    }

                    if (!isTerminated)
                    {
                        throw new ArgumentException("Unterminated dollar-quoted string literal in WHERE condition.", nameof(condition));
                    }

                    outsideQuotes.Append(' ');
                    i = scanIndex - 1;
                    continue;
                }
            }

            if (c == ';')
            {
                throw new ArgumentException("Semicolons are not permitted in WHERE conditions.", nameof(condition));
            }

            if (c == '#' || c == '"' || c == '`')
            {
                throw new ArgumentException($"Unsupported or unsafe character '{c}' in WHERE condition.", nameof(condition));
            }

            if (c == '-' && i + 1 < condition.Length && condition[i + 1] == '-')
            {
                throw new ArgumentException("SQL line comments are not permitted in WHERE conditions.", nameof(condition));
            }

            if (c == '/' && i + 1 < condition.Length && condition[i + 1] == '*')
            {
                throw new ArgumentException("SQL block comments are not permitted in WHERE conditions.", nameof(condition));
            }

            if (c == '*' && i + 1 < condition.Length && condition[i + 1] == '/')
            {
                throw new ArgumentException("SQL block comments are not permitted in WHERE conditions.", nameof(condition));
            }

            if (c == '(')
            {
                parenDepth++;
            }
            else if (c == ')')
            {
                parenDepth--;
                if (parenDepth < 0)
                {
                    throw new ArgumentException("Unbalanced closing parenthesis in WHERE condition.", nameof(condition));
                }
            }

            outsideQuotes.Append(c);
        }

        if (inSingleQuote)
        {
            throw new ArgumentException("Unterminated string literal in WHERE condition.", nameof(condition));
        }

        if (parenDepth != 0)
        {
            throw new ArgumentException("Unbalanced parentheses in WHERE condition.", nameof(condition));
        }

        var unquoted = outsideQuotes.ToString();
        if (ForbiddenWhereKeywordRegex().IsMatch(unquoted))
        {
            throw new ArgumentException("Forbidden SQL keyword detected in WHERE condition.", nameof(condition));
        }
    }

    internal static void ValidateColumnName(string columnName)
    {
        if (columnName.Length > 200)
        {
            throw new ArgumentException("Column name too long.");
        }

        SortParameters.ValidateColumnName(columnName);
    }

    internal static void ValidateParameterName(string paramName)
    {
        if (paramName.Length > 200)
        {
            throw new ArgumentException("Parameter name too long.");
        }

        if (paramName.StartsWith('@') || paramName.StartsWith(':') || paramName.StartsWith('$'))
        {
            paramName = paramName.Substring(1);
        }

        SortParameters.ValidateColumnName(paramName);
    }

    /// <summary>
    /// Specifies the column projection list for the SELECT clause.
    /// </summary>
    /// <param name="columns">The column list to select.</param>
    /// <returns>The current <see cref="CursorSqlBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="columns"/> contains invalid or unsafe projection tokens.</exception>
    public CursorSqlBuilder Select([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ValidateSelectColumns(columns);
        _select = columns;
        return this;
    }

    /// <summary>
    /// Specifies the target SQL database dialect for query generation.
    /// </summary>
    /// <param name="dialect">The target database dialect.</param>
    /// <returns>The current <see cref="CursorSqlBuilder"/> instance.</returns>
    /// <exception cref="ArgumentException">An existing WHERE condition is invalid for the specified <paramref name="dialect"/>.</exception>
    public CursorSqlBuilder UseDialect(DatabaseDialect dialect)
    {
        _dialect = dialect;
        if (_where is not null)
        {
            ValidateWhereCondition(_where, _dialect);
        }
        if (!_hasCustomParameters)
        {
            string prefix = dialect == DatabaseDialect.Oracle ? ":" : "@";
            _cursorParameterName = prefix + "Cursor";
            _limitParameterName = prefix + "__Pagination_Limit__";
        }
        return this;
    }

    /// <summary>
    /// Specifies the source table or view expression for the FROM clause.
    /// </summary>
    /// <param name="table">The table or view expression.</param>
    /// <returns>The current <see cref="CursorSqlBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="table"/> is empty, whitespace, too long, or contains invalid SQL identifier characters.</exception>
    public CursorSqlBuilder From([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        ValidateTableName(table);
        _from = table;
        return this;
    }

    /// <summary>
    /// Specifies the base filter predicate for the WHERE clause.
    /// </summary>
    /// <param name="condition">The SQL filter condition.</param>
    /// <returns>The current <see cref="CursorSqlBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="condition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="condition"/> is empty, unbalanced, contains comments, semicolons, or forbidden SQL keywords.</exception>
    public CursorSqlBuilder Where([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ValidateWhereCondition(condition, _dialect);
        _where = condition;
        return this;
    }

    /// <summary>
    /// Replaces any prior sort clauses with the primary keyset ordering column and direction.
    /// </summary>
    /// <param name="column">Validated SQL column identifier used as the primary keyset sort key.</param>
    /// <param name="direction">Ordering direction applied to <paramref name="column"/>; defaults to <see cref="SortDirection.Ascending"/>.</param>
    /// <returns>This <see cref="CursorSqlBuilder"/> instance for fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> fails identifier validation or exceeds maximum length.</exception>
    public CursorSqlBuilder OrderBy([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string column, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(column);
        ValidateColumnName(column);
        _orderBy.Clear();
        _orderBy.Add((column, direction));
        return this;
    }

    /// <summary>
    /// Appends a secondary tie-breaker sort column to the keyset ordering tuple after <see cref="OrderBy"/>.
    /// </summary>
    /// <param name="column">Validated SQL column identifier appended as a tie-breaker key.</param>
    /// <param name="direction">Ordering direction applied to <paramref name="column"/>; defaults to <see cref="SortDirection.Ascending"/>.</param>
    /// <returns>This <see cref="CursorSqlBuilder"/> instance for fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> fails identifier validation or exceeds maximum length.</exception>
    /// <exception cref="InvalidOperationException"><see cref="OrderBy"/> has not been called prior to this method.</exception>
    public CursorSqlBuilder ThenBy([System.Diagnostics.CodeAnalysis.StringSyntax("sql")] string column, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(column);
        ValidateColumnName(column);
        if (_orderBy.Count == 0)
        {
            throw new InvalidOperationException("You must call OrderBy before calling ThenBy.");
        }
        _orderBy.Add((column, direction));
        return this;
    }

    /// <summary>
    /// Specifies custom parameter names for cursor and limit placeholders in the generated SQL.
    /// </summary>
    /// <param name="cursorParam">The parameter prefix or name for the cursor value.</param>
    /// <param name="limitParam">The parameter name for the row limit.</param>
    /// <returns>The current <see cref="CursorSqlBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cursorParam"/> or <paramref name="limitParam"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="cursorParam"/> or <paramref name="limitParam"/> is invalid.</exception>
    public CursorSqlBuilder WithParameters(string cursorParam = "@Cursor", string limitParam = "@__Pagination_Limit__")
    {
        ArgumentNullException.ThrowIfNull(cursorParam);
        ValidateParameterName(cursorParam);
        ArgumentNullException.ThrowIfNull(limitParam);
        ValidateParameterName(limitParam);
        _cursorParameterName = cursorParam;
        _limitParameterName = limitParam;
        _hasCustomParameters = true;
        return this;
    }

    /// <summary>
    /// Builds the complete SQL query string tailored to the provided cursor pagination parameters.
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters containing window and direction information.</param>
    /// <returns>The generated SQL query string.</returns>
    /// <exception cref="InvalidOperationException">The FROM clause or ORDER BY clause is missing.</exception>
    public string Build(CursorPaginationParameters parameters)
    {
        if (string.IsNullOrWhiteSpace(_from))
            throw new InvalidOperationException("The FROM clause must be specified.");
        if (_orderBy.Count == 0)
            throw new InvalidOperationException("The ORDER BY column must be specified.");

        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var hasCursor = isBackward ? !string.IsNullOrEmpty(parameters.Before) : !string.IsNullOrEmpty(parameters.After);

        var sb = new StringBuilder();
        sb.Append("SELECT ").Append(_select).Append(" FROM ").Append(_from);

        var hasBaseWhere = !string.IsNullOrWhiteSpace(_where);
        if (hasBaseWhere)
        {
            ValidateWhereCondition(_where!, _dialect);
        }
        if (hasBaseWhere || hasCursor)
        {
            sb.Append(" WHERE ");
            if (hasBaseWhere)
            {
                sb.Append('(').Append(_where).Append(')');
            }

            if (hasCursor)
            {
                if (hasBaseWhere)
                    sb.Append(" AND ");

                bool allSameDirection = true;
                var firstDirection = _orderBy[0].Direction;
                for (int i = 1; i < _orderBy.Count; i++)
                {
                    if (_orderBy[i].Direction != firstDirection)
                    {
                        allSameDirection = false;
                        break;
                    }
                }

                if ((_dialect == DatabaseDialect.PostgreSql || _dialect == DatabaseDialect.MySql) && allSameDirection && _orderBy.Count > 1)
                {
                    sb.Append('(');
                    for (int i = 0; i < _orderBy.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(_orderBy[i].Column);
                    }
                    sb.Append(')');

                    var isAscending = firstDirection == SortDirection.Ascending;
                    var useGreaterThan = isBackward ? !isAscending : isAscending;
                    sb.Append(useGreaterThan ? " > " : " < ");

                    sb.Append('(');
                    for (int i = 0; i < _orderBy.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(_cursorParameterName).Append(i);
                    }
                    sb.Append(')');
                }
                else
                {
                    sb.Append('(');
                    for (int i = 0; i < _orderBy.Count; i++)
                    {
                        if (i > 0) sb.Append(" OR ");
                        sb.Append('(');
                        for (int j = 0; j <= i; j++)
                        {
                            var col = _orderBy[j];
                            var paramName = _orderBy.Count == 1 ? _cursorParameterName : $"{_cursorParameterName}{j}";
                            if (j > 0) sb.Append(" AND ");
                            if (j == i)
                            {
                                var isAscending = col.Direction == SortDirection.Ascending;
                                var useGreaterThan = isBackward ? !isAscending : isAscending;
                                sb.Append(col.Column).Append(useGreaterThan ? " > " : " < ").Append(paramName);
                            }
                            else
                            {
                                sb.Append(col.Column).Append(" = ").Append(paramName);
                            }
                        }
                        sb.Append(')');
                    }
                    sb.Append(')');
                }
            }
        }

        sb.Append(" ORDER BY ");
        for (int i = 0; i < _orderBy.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            var col = _orderBy[i];
            var currentAscending = col.Direction == SortDirection.Ascending;
            if (isBackward) currentAscending = !currentAscending;
            sb.Append(col.Column).Append(currentAscending ? " ASC" : " DESC");
        }

        if (_dialect == DatabaseDialect.SqlServer || _dialect == DatabaseDialect.Oracle)
        {
            sb.Append(" OFFSET 0 ROWS FETCH NEXT ").Append(_limitParameterName).Append(" ROWS ONLY");
        }
        else
        {
            sb.Append(" LIMIT ").Append(_limitParameterName);
        }

        return sb.ToString();
    }
}

