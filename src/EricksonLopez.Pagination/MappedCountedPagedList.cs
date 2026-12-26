// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

internal sealed class MappedCountedPagedList<TSource, TResult> : MappedPagedList<TSource, TResult>, ICountedPagedList<TResult>
{
    private readonly ICountedPagedList<TSource> _countedSource;

    public MappedCountedPagedList(ICountedPagedList<TSource> source, Func<TSource, TResult> selector)
        : base(source, selector)
    {
        _countedSource = source;
    }

    public long ExactTotalCount => _countedSource.ExactTotalCount;

    long ICountedPagedList.TotalCount => _countedSource.ExactTotalCount;
}
