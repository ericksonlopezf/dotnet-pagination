// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Internal;

internal static class FilterDslParser
{
    // Ordered from longest to shortest to avoid prefix conflicts (e.g., >= before >)
    private static readonly (string Token, FilterOp Op)[] Operators =
    [
        ("!=",  FilterOp.NotEqual),
        (">=",  FilterOp.GreaterThanOrEqual),
        ("<=",  FilterOp.LessThanOrEqual),
        ("~=",  FilterOp.Contains),
        ("^=",  FilterOp.StartsWith),
        ("$=",  FilterOp.EndsWith),
        (">",   FilterOp.GreaterThan),
        ("<",   FilterOp.LessThan),
        ("=",   FilterOp.Equal),
    ];

    public static FilterClause? Parse(ReadOnlySpan<char> segment, FilterUnknownFieldBehavior unknownFieldBehavior, IEnumerable<string>? customOperatorTokens = null)
    {
        bool negate = false;
        if (!segment.IsEmpty && segment[0] == '!')
        {
            negate = true;
            segment = segment[1..].TrimStart();
        }

        int opIdx = 0;
        while (opIdx < segment.Length && (char.IsLetterOrDigit(segment[opIdx]) || segment[opIdx] == '_' || segment[opIdx] == '.'))
        {
            opIdx++;
        }

        if (opIdx == 0 || opIdx == segment.Length) return null;

        var fieldNameSpan = segment[..opIdx].Trim();

        if (fieldNameSpan.Length > 128)
        {
            if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
            {
                throw new ArgumentException("Invalid filter segment: property name exceeds maximum allowed length of 128 characters.");
            }
            return null;
        }

        var remainder = segment[opIdx..].TrimStart();

        FilterOp? matchedOp = null;
        string? matchedCustomOp = null;
        ReadOnlySpan<char> valueSpan = default;

        if (customOperatorTokens != null)
        {
            foreach (var token in customOperatorTokens)
            {
                if (remainder.StartsWith(token.AsSpan(), StringComparison.Ordinal))
                {
                    matchedOp = FilterOp.Custom;
                    matchedCustomOp = token;
                    valueSpan = remainder[token.Length..].Trim();
                    break;
                }
            }
        }

        if (matchedOp is null)
        {
            foreach (var (token, op) in Operators)
            {
                if (remainder.StartsWith(token.AsSpan(), StringComparison.Ordinal))
                {
                    matchedOp = op;
                    valueSpan = remainder[token.Length..].Trim();
                    break;
                }
            }
        }

        if (matchedOp is null)
        {
            if (unknownFieldBehavior == FilterUnknownFieldBehavior.ThrowException)
            {
                throw new ArgumentException($"Invalid filter segment: '{segment.ToString()}'. Unknown operator.");
            }
            return null;
        }

        string valueStr;
        if (valueSpan.Length >= 2 && valueSpan[0] == '"' && valueSpan[^1] == '"')
        {
            valueStr = valueSpan[1..^1].ToString().Replace("\\\"", "\"");
        }
        else
        {
            valueStr = valueSpan.ToString();
        }

        valueStr = valueStr.Replace("%7C", "|", StringComparison.OrdinalIgnoreCase);

        return new FilterClause
        {
            FieldName = fieldNameSpan.ToString(),
            Op = matchedOp.Value,
            CustomOp = matchedCustomOp,
            Value = valueStr,
            Negate = negate
        };
    }
}

