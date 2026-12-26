// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

internal static class PaginationParametersExtensions
{
    public static int GetSkip(this PaginationParameters parameters)
    {
        long skip = parameters.GetOffset();
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }
        return (int)skip;
    }
}


