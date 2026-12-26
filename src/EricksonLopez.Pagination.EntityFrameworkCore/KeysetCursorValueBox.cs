// Copyright © Erickson Lopez. MIT License.
namespace EricksonLopez.Pagination.EntityFrameworkCore;

internal sealed class KeysetCursorValueBox<TValue>
{
    public readonly TValue Value;
    public KeysetCursorValueBox(TValue value) => Value = value;
}
