// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Wraps cursor key values in a closure object so LINQ providers parameterize values instead of embedding expression constants.
/// </summary>
internal sealed class MongoCursorValueBox<TValue>
{
    public TValue? Value { get; set; }

    public static MemberExpression CreateExpression(TValue? value)
    {
        var box = new MongoCursorValueBox<TValue> { Value = value };
        var valueProperty = typeof(MongoCursorValueBox<TValue>).GetProperty(nameof(Value))!;
        return Expression.Property(Expression.Constant(box, typeof(MongoCursorValueBox<TValue>)), valueProperty);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "MongoKeysetBuilder relies on dynamic LINQ expression construction.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Value property is preserved on MongoCursorValueBox<TValue>.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EricksonLopez.Pagination.MongoDB is not NativeAOT compatible.")]
    public static MemberExpression CreateDynamicExpression(object? value, Type targetType)
    {
        var boxType = typeof(MongoCursorValueBox<>).MakeGenericType(targetType);
        var box = Activator.CreateInstance(boxType)!;
        var valueProperty = boxType.GetProperty(nameof(Value))!;
        valueProperty.SetValue(box, value);
        return Expression.Property(Expression.Constant(box, boxType), valueProperty);
    }
}
