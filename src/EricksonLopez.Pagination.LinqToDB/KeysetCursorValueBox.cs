// Copyright © Erickson Lopez. MIT License.
namespace EricksonLopez.Pagination.LinqToDB;

internal sealed class KeysetCursorValueBox<TValue>
{
    public readonly TValue Value;
    public KeysetCursorValueBox(TValue value) => Value = value;
}
