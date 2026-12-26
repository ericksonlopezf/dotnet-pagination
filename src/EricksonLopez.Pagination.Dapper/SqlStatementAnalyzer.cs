// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Pagination.Dapper;

/// <summary>
/// Provides dialect-aware lexical analysis and top-level predicate insertion utilities for SQL queries.
/// </summary>
public static class SqlStatementAnalyzer
{
    /// <summary>
    /// Determines whether the final top-level query in <paramref name="sql"/> already contains a <c>WHERE</c> clause.
    /// </summary>
    /// <param name="sql">The SQL statement to analyze.</param>
    /// <returns><see langword="true"/> if a top-level <c>WHERE</c> clause is present in the final query branch; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is null or whitespace.</exception>
    public static bool HasTopLevelWhereClause(string sql)
    {
        AnalyzeTopLevelQuery(sql, out bool hasWhere, out _);
        return hasWhere;
    }

    /// <summary>
    /// Appends a keyset or filter <paramref name="predicate"/> to the final top-level query branch of <paramref name="sql"/>,
    /// placing it before any trailing top-level <c>GROUP BY</c> or <c>HAVING</c> clause and connecting with <c>WHERE</c> or <c>AND</c>.
    /// </summary>
    /// <param name="sql">The base SQL statement.</param>
    /// <param name="predicate">The filter predicate expression to inject.</param>
    /// <returns>The rewritten SQL statement containing <paramref name="predicate"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="sql"/> or <paramref name="predicate"/> is null or whitespace.</exception>
    public static string AppendCursorFilter(string sql, string predicate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentException.ThrowIfNullOrWhiteSpace(predicate);

        AnalyzeTopLevelQuery(sql, out bool hasWhere, out int tailClauseIndex);
        string whereConnector = hasWhere ? "AND" : "WHERE";
        if (tailClauseIndex >= 0)
        {
            string prefix = sql[..tailClauseIndex].TrimEnd();
            string suffix = sql[tailClauseIndex..];
            return $"{prefix} {whereConnector} {predicate} {suffix}";
        }

        return $"{sql} {whereConnector} {predicate}";
    }

    /// <summary>
    /// Lexically scans <paramref name="sql"/> at parenthesis depth 0—skipping quoted identifiers, string literals
    /// (including PostgreSQL <c>$$</c> / <c>$tag$</c> dollar-quoted strings), line comments, and block comments—to
    /// determine whether the final top-level query branch has a <c>WHERE</c> clause and where any trailing
    /// <c>GROUP BY</c> or <c>HAVING</c> clause begins.
    /// </summary>
    /// <param name="sql">The SQL statement to analyze.</param>
    /// <param name="hasWhere">When this method returns, <see langword="true"/> if a top-level <c>WHERE</c> clause exists in the final set branch.</param>
    /// <param name="tailClauseIndex">
    /// When this method returns, the zero-based character index of the first top-level <c>GROUP BY</c> or <c>HAVING</c>
    /// clause in the final set branch, or <c>-1</c> if none exists.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is null or whitespace.</exception>
    public static void AnalyzeTopLevelQuery(string sql, out bool hasWhere, out int tailClauseIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        hasWhere = false;
        tailClauseIndex = -1;
        int depth = 0;
        int i = 0;
        int length = sql.Length;

        while (i < length)
        {
            char c = sql[i];

            if (c == '\'' || c == '"' || c == '`')
            {
                char quote = c;
                i++;
                while (i < length)
                {
                    if (sql[i] == quote)
                    {
                        i++;
                        if (i < length && sql[i] == quote)
                        {
                            i++;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '[')
            {
                i++;
                while (i < length)
                {
                    if (sql[i] == ']')
                    {
                        i++;
                        if (i < length && sql[i] == ']')
                        {
                            i++;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '$' && TrySkipDollarQuotedString(sql, ref i, out _))
            {
                continue;
            }

            if (c == '-' && i + 1 < length && sql[i + 1] == '-')
            {
                i += 2;
                while (i < length && sql[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < length && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (c == '(')
            {
                depth++;
                i++;
                continue;
            }

            if (c == ')')
            {
                if (depth > 0)
                {
                    depth--;
                }

                i++;
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int wordStart = i;
                bool prevIsQualifier = wordStart > 0 && sql[wordStart - 1] is '.' or '@' or ':' or '$';
                i++;
                while (i < length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_'))
                {
                    i++;
                }

                if (depth == 0 && !prevIsQualifier)
                {
                    ReadOnlySpan<char> word = sql.AsSpan(wordStart, i - wordStart);
                    if (word.Equals("WHERE", StringComparison.OrdinalIgnoreCase))
                    {
                        hasWhere = true;
                    }
                    else if (word.Equals("UNION", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("INTERSECT", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("EXCEPT", StringComparison.OrdinalIgnoreCase))
                    {
                        hasWhere = false;
                        tailClauseIndex = -1;
                    }
                    else if (word.Equals("HAVING", StringComparison.OrdinalIgnoreCase))
                    {
                        if (tailClauseIndex < 0)
                        {
                            tailClauseIndex = wordStart;
                        }
                    }
                    else if (word.Equals("GROUP", StringComparison.OrdinalIgnoreCase))
                    {
                        int next = i;
                        while (next < length && char.IsWhiteSpace(sql[next]))
                        {
                            next++;
                        }

                        if (next + 2 <= length &&
                            sql.AsSpan(next, 2).Equals("BY", StringComparison.OrdinalIgnoreCase) &&
                            (next + 2 == length || !(char.IsLetterOrDigit(sql[next + 2]) || sql[next + 2] == '_')))
                        {
                            if (tailClauseIndex < 0)
                            {
                                tailClauseIndex = wordStart;
                            }
                        }
                    }
                }

                continue;
            }

            i++;
        }
    }

    internal static bool TrySkipDollarQuotedString(string sql, ref int index, out bool isTerminated)
    {
        isTerminated = false;
        int length = sql.Length;
        int tagStart = index + 1;
        if (tagStart >= length)
        {
            return false;
        }

        int tagEnd = tagStart;
        if (sql[tagStart] != '$')
        {
            if (!(char.IsLetter(sql[tagStart]) || sql[tagStart] == '_'))
            {
                return false;
            }

            tagEnd++;
            while (tagEnd < length && (char.IsLetterOrDigit(sql[tagEnd]) || sql[tagEnd] == '_'))
            {
                tagEnd++;
            }

            if (tagEnd >= length || sql[tagEnd] != '$')
            {
                return false;
            }
        }

        ReadOnlySpan<char> delimiter = sql.AsSpan(index, tagEnd - index + 1);
        int searchStart = tagEnd + 1;
        int closeOffset = sql.AsSpan(searchStart).IndexOf(delimiter, StringComparison.Ordinal);
        if (closeOffset >= 0)
        {
            isTerminated = true;
            index = searchStart + closeOffset + delimiter.Length;
        }
        else
        {
            index = length;
        }

        return true;
    }
}
