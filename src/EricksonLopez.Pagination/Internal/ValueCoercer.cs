// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace EricksonLopez.Pagination.Internal;

/// <summary>
/// Provides centralized, culture-invariant type coercion logic.
/// </summary>
internal static class ValueCoercer
{
    /// <summary>
    /// Attempts to coerce a string value into the target type safely using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    public static bool TryCoerce(string value, Type targetType, [NotNullWhen(true)] out object? result)
    {
        if (targetType == typeof(string))
        {
            result = value;
            return true;
        }

        targetType = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (targetType.IsEnum)
        {
            if (Enum.TryParse(targetType, value, ignoreCase: true, out var enumResult) &&
                IsValidEnumValue(targetType, enumResult))
            {
                result = enumResult;
                return true;
            }
            result = null;
            return false;
        }

        try
        {
            if (targetType == typeof(bool) && bool.TryParse(value, out var boolResult))
            {
                result = boolResult;
                return true;
            }
            if (targetType == typeof(int) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intResult))
            {
                result = intResult;
                return true;
            }
            if (targetType == typeof(long) && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longResult))
            {
                result = longResult;
                return true;
            }
            if (targetType == typeof(double) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleResult))
            {
                result = doubleResult;
                return true;
            }
            if (targetType == typeof(float) && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var floatResult))
            {
                result = floatResult;
                return true;
            }
            if (targetType == typeof(decimal) && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var decimalResult))
            {
                result = decimalResult;
                return true;
            }
            if (targetType == typeof(Guid) && Guid.TryParse(value, out var guidResult))
            {
                result = guidResult;
                return true;
            }
            if (targetType == typeof(DateTime) && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtResult))
            {
                result = dtResult;
                return true;
            }
            if (targetType == typeof(DateTimeOffset) && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtoResult))
            {
                result = dtoResult;
                return true;
            }
            if (targetType == typeof(DateOnly) && DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var doResult))
            {
                result = doResult;
                return true;
            }
            if (targetType == typeof(TimeOnly) && TimeOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var toResult))
            {
                result = toResult;
                return true;
            }
            if (targetType == typeof(TimeSpan) && TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var tsResult))
            {
                result = tsResult;
                return true;
            }

            if (typeof(IConvertible).IsAssignableFrom(targetType))
            {
                result = Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException or ArgumentException or NotSupportedException)
        {
            // Specifically only catch exceptions that signify parsing failures.
        }

        result = null;
        return false;
    }

    internal static bool IsValidEnumValue(Type enumType, object value)
    {
        if (!enumType.IsDefined(typeof(FlagsAttribute), inherit: false))
        {
            return Enum.IsDefined(enumType, value);
        }

        ulong allBits = 0;
        foreach (var defined in Enum.GetValuesAsUnderlyingType(enumType))
        {
            allBits |= ConvertEnumToUInt64(enumType, defined);
        }

        ulong targetBits = ConvertEnumToUInt64(enumType, value);
        return (targetBits & ~allBits) == 0;
    }

    private static ulong ConvertEnumToUInt64(Type enumType, object value)
    {
        var underlying = Enum.GetUnderlyingType(enumType);
        if (underlying == typeof(sbyte) || underlying == typeof(short) || underlying == typeof(int) || underlying == typeof(long))
        {
            return unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture));
        }

        return Convert.ToUInt64(value, CultureInfo.InvariantCulture);
    }
}
