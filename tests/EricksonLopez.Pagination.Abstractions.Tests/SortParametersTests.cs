// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace EricksonLopez.Pagination.Abstractions.Tests;

public class SortParametersTests
{
    [Fact]
    public void Empty_WhenAccessed_HasNoValue()
    {
        var empty = SortParameters.Empty;
        empty.Value.Should().BeNull();
        empty.HasValue.Should().BeFalse();
    }

    [Fact]
    public void From_WithValidString_SetsRawString()
    {
        var value = "name asc";
        var parameters = SortParameters.From(value);
        parameters.Value.Should().Be(value);
        parameters.HasValue.Should().BeTrue();
    }

    [Fact]
    public void ToString_WhenEvaluated_ReturnsRawStringOrEmpty()
    {
        SortParameters.Empty.ToString().Should().BeEmpty();
        SortParameters.From("abc").ToString().Should().Be("abc");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void TryParse_ShouldReturnFalseAndEmpty_ForWhiteSpace(string? value)
    {
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeFalse();
        result.Should().Be(SortParameters.Empty);
    }

    [Fact]
    public void TryParse_ShouldReturnFalse_ForNull()
    {
        var success = SortParameters.TryParse(null, null, out var result);
        success.Should().BeFalse();
    }



    [Fact]
    public void TryParse_ShouldReturnTrue_ForValidString()
    {
        var value = "name desc";
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeTrue();
        result.Value.Should().Be(value);
    }

    [Fact]
    public void TryParse_ShouldReturnTrue_ForMultipleColumns()
    {
        var value = "name asc, age desc, date";
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeTrue();
        result.Value.Should().Be(value);
    }

    [Fact]
    public void TryParse_ShouldReturnTrue_AndIgnoreEmptyPart()
    {
        // Verifies the branch where part.IsEmpty is true
        var value = "name asc,,age desc";
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeTrue(); // It should ignore empty parts!
        result.Value.Should().Be(value);
    }

    [Fact]
    public void Parse_NullInput_ShouldThrowArgumentNullException()
    {
        Action act = () => SortParameters.Parse(null!, null);
        act.Should().Throw<ArgumentNullException>().WithParameterName("s");
    }

    [Theory]
    [InlineData("name asc desc")]
    [InlineData("name something")]
    [InlineData("first name asc")]
    [InlineData("first second third desc")]
    public void Parse_ShouldThrowFormatException_ForInvalidString(string value)
    {
        Action act = () => SortParameters.Parse(value, null);
        act.Should().Throw<FormatException>()
           .WithMessage($"*The string '{value}' is not a valid sort expression.*");

        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeFalse();
        result.Should().Be(SortParameters.Empty);
    }

    [Theory]
    [InlineData("name  asc")]
    [InlineData(" asc")]
    [InlineData("name asc, ")]
    public void TryParse_ShouldReturnTrue_ForValidEdgeCases(string value)
    {
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeTrue();
    }

#pragma warning disable S2699 // Tests should include assertions
    [Property]
    public bool TryParse_Idempotence_Property(string input)
    {
        if (input is null) return true;
        var firstParse = SortParameters.TryParse(input, null, out var firstResult);
        if (!firstParse || firstResult.Value is null)
        {
            return true;
        }

        var secondParse = SortParameters.TryParse(firstResult.Value, null, out var secondResult);
        return secondParse && secondResult.Value == firstResult.Value;
    }
#pragma warning restore S2699

    [Fact]
    public void TryParse_ShouldReturnFalse_ForOnlyCommas()
    {
        var success = SortParameters.TryParse(",", null, out var result);
        success.Should().BeFalse();
    }

    [Fact]
    public void Parse_ShouldReturnParameters_ForValidString()
    {
        var value = "name desc";
        var result = SortParameters.Parse(value, null);
        result.Value.Should().Be(value);
    }

    [Fact]
    public void ValidateColumnName_ValidName_ShouldNotThrow()
    {
        var act = () => SortParameters.ValidateColumnName("ValidName");
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("Invalid Name")]
    [InlineData("Invalid-Name")]
    [InlineData("Name;Drop Table")]
    public void ValidateColumnName_InvalidName_ShouldThrowArgumentException(string invalidName)
    {
        var act = () => SortParameters.ValidateColumnName(invalidName);
        act.Should().Throw<ArgumentException>().WithMessage("*Invalid characters in sort column name*");
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_ValidName_ShouldNotThrow()
    {
        var allowed = new[] { "Name", "Age" };
        var act = () => SortParameters.ValidateColumnName("age", allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_InvalidName_ShouldThrowInvalidOperationException()
    {
        var allowed = new[] { "Name", "Age" };
        var act = () => SortParameters.ValidateColumnName("Email", allowed);
        act.Should().Throw<InvalidOperationException>().WithMessage("*not permitted*");
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_InvalidName_ShouldThrowInvalidOperationException()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Age" };
        var act = () => SortParameters.ValidateColumnName("Email", allowed);
        act.Should().Throw<InvalidOperationException>().WithMessage("*not permitted*");
    }

    [Fact]
    public void ValidateColumnName_AllowListBypassesRegex_WhenValid()
    {
        // SEC-02 remediation: Name;Drop is invalid per regex, syntax check rejects it even if present in allowlist
        var allowed = new[] { "Name;Drop" };
        var act = () => SortParameters.ValidateColumnName("Name;Drop", allowed);
        act.Should().Throw<ArgumentException>().WithMessage("*Invalid characters in sort column name*");
    }

    [Theory]
    [InlineData("Customer.Age; DROP TABLE Users--")]
    [InlineData("Customer.Id OR 1=1")]
    [InlineData("Customer.Name'--")]
    [InlineData("Customer./*comment*/Age")]
    public void ValidateColumnName_WithAllowList_SqlInjectionInSubSegment_ThrowsArgumentException(string maliciousColumn)
    {
        var allowed = new[] { "Customer" };
        var act = () => SortParameters.ValidateColumnName(maliciousColumn, allowed);
        act.Should().Throw<ArgumentException>()
           .WithMessage("*Invalid characters in sort column name*");
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_SqlInjectionInSubSegment_ThrowsArgumentException()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Customer" };
        var act = () => SortParameters.ValidateColumnName("Customer.Age; DROP TABLE Users--", (IReadOnlySet<string>)allowed);
        act.Should().Throw<ArgumentException>()
           .WithMessage("*Invalid characters in sort column name*");
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_ExceedsMaxLength_ThrowsArgumentException()
    {
        var allowed = new[] { "Customer" };
        var maliciousColumn = "Customer." + new string('a', 200); // 209 chars
        var act = () => SortParameters.ValidateColumnName(maliciousColumn, allowed);
        act.Should().Throw<ArgumentException>()
           .WithMessage("*exceeds the maximum allowed length of 200 characters*");
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_ExceedsMaxLength_ThrowsArgumentException()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Customer" };
        var maliciousColumn = "Customer." + new string('a', 200); // 209 chars
        var act = () => SortParameters.ValidateColumnName(maliciousColumn, (IReadOnlySet<string>)allowed);
        act.Should().Throw<ArgumentException>()
           .WithMessage("*exceeds the maximum allowed length of 200 characters*");
    }

    [Theory]
    [InlineData("Customer.Address.City")]
    [InlineData("Customer.Name")]
    [InlineData("Customer.Account_Balance")]
    public void ValidateColumnName_WithAllowList_ValidNestedProperty_RootMatch_Succeeds(string validColumn)
    {
        var allowed = new[] { "Customer" };
        var act = () => SortParameters.ValidateColumnName(validColumn, allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_ValidIdentifierNotInAllowList_ThrowsInvalidOperationException()
    {
        var allowed = new[] { "Customer" };
        var act = () => SortParameters.ValidateColumnName("SecretData", allowed);
        act.Should().Throw<InvalidOperationException>()
           .WithMessage("*Sorting on property 'SecretData' is not permitted.*");
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_ExactDotMatch_ShouldNotThrow()
    {
        var allowed = new[] { "Order.Id" };
        var act = () => SortParameters.ValidateColumnName("Order.Id", allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_ExactDotMatch_ShouldNotThrow()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Order.Id" };
        var act = () => SortParameters.ValidateColumnName("Order.Id", (IReadOnlySet<string>)allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_RootSegmentMatch_ShouldNotThrow()
    {
        // dotIndex = 1 ("a.b") to kill dotIndex != +1 mutant
        var allowed = new[] { "a" };
        var act = () => SortParameters.ValidateColumnName("a.b", allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithAllowList_InvalidRootSegmentMatch_ShouldThrow()
    {
        // Tests dotIndex != -1 || allowedProperties.Contains(rootSegment) mutant
        var allowed = new[] { "Customer" };
        var act = () => SortParameters.ValidateColumnName("Order.Id", allowed);
        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("first name asc")]
    [InlineData("first name desc")]
    public void TryParse_InvalidColumnWithSpaces_ReturnsFalse(string value)
    {
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeFalse();
        result.Should().Be(default(SortParameters));
    }

    [Theory]
    [InlineData(",name asc")]
    [InlineData("name asc,")]
    public void TryParse_LeadingOrTrailingComma_ReturnsTrue(string value)
    {
        var success = SortParameters.TryParse(value, null, out var result);
        success.Should().BeTrue();
    }
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ValidateColumnName_NullOrWhiteSpace_ShouldThrowArgumentException(string? invalidName)
    {
#pragma warning disable CS8604 // Possible null reference argument
        var act = () => SortParameters.ValidateColumnName(invalidName!);
        act.Should().Throw<ArgumentException>()
           .WithMessage("*Column name cannot be null or whitespace.*");

        // Also test the IReadOnlySet overload
        var set = new HashSet<string>();
        var act2 = () => SortParameters.ValidateColumnName(invalidName!, (IReadOnlySet<string>)set);
        act2.Should().Throw<ArgumentException>()
            .WithMessage("*Column name cannot be null or whitespace.*");
#pragma warning restore CS8604 // Possible null reference argument
    }

    [Fact]
    public void ValidateColumnName_ExceedsMaxLength_ShouldThrowArgumentException()
    {
        var longName = new string('a', 201);
        var act = () => SortParameters.ValidateColumnName(longName);
        act.Should().Throw<ArgumentException>().WithMessage("*exceeds the maximum allowed length of 200 characters*");
    }

    [Fact]
    public void ValidateColumnName_ExactlyMaxLength_ShouldNotThrow()
    {
        var longName = new string('a', 200); // exactly 200 valid chars
        var act = () => SortParameters.ValidateColumnName(longName);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_ValidName_ShouldNotThrow()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Age" };
        var act = () => SortParameters.ValidateColumnName("age", allowed);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_AsIEnumerable_ShouldNotThrow()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Age" };
        IEnumerable<string> enumerable = allowed;
        var act = () => SortParameters.ValidateColumnName("age", enumerable);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_AsIEnumerable_InvalidName_ShouldThrow()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Age" };
        IEnumerable<string> enumerable = allowed;
        var act = () => SortParameters.ValidateColumnName("Email", enumerable);
        act.Should().Throw<InvalidOperationException>().WithMessage("*not permitted*");
    }

    [Fact]
    public void ValidateColumnName_WithIReadOnlySet_NullSet_ShouldThrowArgumentNullException()
    {
        IReadOnlySet<string> allowed = null!;
        var act = () => SortParameters.ValidateColumnName("age", allowed);
        act.Should().Throw<ArgumentNullException>().WithParameterName("allowedProperties");
    }

    [Fact]
    public void Equality_ShouldWorkAsExpected_ForRecordStruct()
    {
        var param1 = SortParameters.From("name asc");
        var param2 = SortParameters.From("name asc");
        var param3 = SortParameters.From("age desc");

        param1.Should().Be(param2);
        (param1 == param2).Should().BeTrue();
        (param1 != param3).Should().BeTrue();
        param1.GetHashCode().Should().Be(param2.GetHashCode());
    }

    [Property]
    public void From_WithNonNullString_PreservesStringAndHasValue(NonNull<string> nonNull)
    {
        var val = nonNull.Get;
        var p = SortParameters.From(val);
        p.Value.Should().Be(val);
        p.HasValue.Should().Be(!string.IsNullOrWhiteSpace(val));
        p.ToString().Should().Be(val);
    }

    [Property]
    public void Equality_IsReflexive_ForAnyString(NonNull<string> nonNull)
    {
        var val = nonNull.Get;
        var p1 = SortParameters.From(val);
        var p2 = SortParameters.From(val);
        p1.Should().Be(p2);
        (p1 == p2).Should().BeTrue();
        p1.GetHashCode().Should().Be(p2.GetHashCode());
    }

    [Property]
    public void ValidateColumnName_ValidAlphanumericNames_NeverThrows(PositiveInt lengthSeed)
    {
        int len = (lengthSeed.Get % 50) + 1; // 1 to 50 chars
        var name = new string('A', len);
        Action act = () => SortParameters.ValidateColumnName(name);
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_WithFrozenSet_ExactAndRootMatch_ShouldSucceedAndRejectDisallowed()
    {
        var frozen = new[] { "Customer", "Order.Id" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

        Action rootMatch = () => SortParameters.ValidateColumnName("customer.address.city", (IReadOnlySet<string>)frozen);
        rootMatch.Should().NotThrow();

        Action exactDotMatch = () => SortParameters.ValidateColumnName("order.id", (IReadOnlySet<string>)frozen);
        exactDotMatch.Should().NotThrow();

        Action disallowedDot = () => SortParameters.ValidateColumnName("Order.Total", (IReadOnlySet<string>)frozen);
        disallowedDot.Should().Throw<InvalidOperationException>().WithMessage("*Sorting on property 'Order.Total' is not permitted.*");

        Action disallowedPlain = () => SortParameters.ValidateColumnName("Secret", (IReadOnlySet<string>)frozen);
        disallowedPlain.Should().Throw<InvalidOperationException>().WithMessage("*Sorting on property 'Secret' is not permitted.*");
    }

    [Fact]
    public void ValidateColumnName_WithCustomReadOnlySetFallback_ExactAndRootMatch_ShouldSucceedAndRejectDisallowed()
    {
        IReadOnlySet<string> customSet = new CustomReadOnlyStringSet("Customer", "Order.Id");

        Action rootMatch = () => SortParameters.ValidateColumnName("customer.address.city", customSet);
        rootMatch.Should().NotThrow();

        Action exactDotMatch = () => SortParameters.ValidateColumnName("order.id", customSet);
        exactDotMatch.Should().NotThrow();

        Action disallowedDot = () => SortParameters.ValidateColumnName("Order.Total", customSet);
        disallowedDot.Should().Throw<InvalidOperationException>().WithMessage("*Sorting on property 'Order.Total' is not permitted.*");

        Action disallowedPlain = () => SortParameters.ValidateColumnName("Secret", customSet);
        disallowedPlain.Should().Throw<InvalidOperationException>().WithMessage("*Sorting on property 'Secret' is not permitted.*");
    }

    [Fact]
    public void ValidateColumnName_WithHashSetCustomComparerWithoutAlternateLookup_FallsBackCleanly()
    {
        var hashSet = new HashSet<string>(new NonAlternateCaseInsensitiveComparer()) { "Customer", "Order.Id" };

        Action rootMatch = () => SortParameters.ValidateColumnName("customer.name", (IReadOnlySet<string>)hashSet);
        rootMatch.Should().NotThrow();

        Action disallowed = () => SortParameters.ValidateColumnName("Secret", (IReadOnlySet<string>)hashSet);
        disallowed.Should().Throw<InvalidOperationException>();
    }

    private sealed class NonAlternateCaseInsensitiveComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj);
    }

    private sealed class CustomReadOnlyStringSet(params string[] items) : IReadOnlySet<string>
    {
        private readonly HashSet<string> _inner = new(items, StringComparer.OrdinalIgnoreCase);
        public int Count => _inner.Count;
        public bool Contains(string item) => _inner.Contains(item);
        public bool IsProperSubsetOf(IEnumerable<string> other) => _inner.IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<string> other) => _inner.IsProperSupersetOf(other);
        public bool IsSubsetOf(IEnumerable<string> other) => _inner.IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<string> other) => _inner.IsSupersetOf(other);
        public bool Overlaps(IEnumerable<string> other) => _inner.Overlaps(other);
        public bool SetEquals(IEnumerable<string> other) => _inner.SetEquals(other);
        public IEnumerator<string> GetEnumerator() => _inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}




