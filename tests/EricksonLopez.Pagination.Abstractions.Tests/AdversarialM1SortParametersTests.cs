// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Abstractions.Tests;

public class AdversarialM1SortParametersTests
{
    private static readonly string[] AllowedRoots = ["User", "Customer", "Account"];
    private static readonly HashSet<string> AllowedRootsSet = new(AllowedRoots, StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("User.Age; DROP TABLE Users--")]
    [InlineData("User.Age; TRUNCATE TABLE Users;")]
    [InlineData("User.Age' OR '1'='1")]
    [InlineData("User.Age\" OR \"1\"=\"1\"")]
    [InlineData("User.Age--")]
    [InlineData("User.Age/*comment*/")]
    [InlineData("User.Age#comment")]
    [InlineData("User.Age UNION SELECT * FROM Passwords")]
    [InlineData("User.Age UNION ALL SELECT username, password FROM users")]
    [InlineData("User.Age; EXEC xp_cmdshell('dir');")]
    [InlineData("User.Age; SHUTDOWN;")]
    [InlineData("User.Age WHERE 1=1")]
    [InlineData("User.Age AND 1=1")]
    [InlineData("User.Age OR 1=1")]
    [InlineData("User.Age (NOLOCK)")]
    [InlineData("User.Age HAVING 1=1")]
    [InlineData("User.Age GROUP BY Id")]
    [InlineData("User.Age ORDER BY 1")]
    [InlineData("User.Age LIMIT 10")]
    [InlineData("User.Age OFFSET 5")]
    public void ValidateColumnName_DotNavigationSqlInjectionPayloads_ThrowsArgumentException(string maliciousColumn)
    {
        // Challenge 1: IEnumerable<string> overload with root "User" allowed
        Action actEnumerable = () => SortParameters.ValidateColumnName(maliciousColumn, AllowedRoots);
        actEnumerable.Should().Throw<ArgumentException>()
            .WithMessage("*Invalid characters in sort column name*");

        // Challenge 2: IReadOnlySet<string> overload with root "User" allowed
        Action actSet = () => SortParameters.ValidateColumnName(maliciousColumn, (IReadOnlySet<string>)AllowedRootsSet);
        actSet.Should().Throw<ArgumentException>()
            .WithMessage("*Invalid characters in sort column name*");

        // Challenge 3: Parameterless / null allowlist
        Action actNoAllowList = () => SortParameters.ValidateColumnName(maliciousColumn);
        actNoAllowList.Should().Throw<ArgumentException>()
            .WithMessage("*Invalid characters in sort column name*");
    }

    [Theory]
    [InlineData("User.<script>alert('xss')</script>")]
    [InlineData("User.<svg/onload=alert(1)>")]
    [InlineData("User.Age\0")]
    [InlineData("User.Age\r\n")]
    [InlineData("User.Age\t")]
    [InlineData("User.Age ")]
    [InlineData(" User.Age")]
    [InlineData("User..Age")]
    [InlineData(".User.Age")]
    [InlineData("User.Age.")]
    [InlineData("User.Age[0]")]
    [InlineData("User.Age{0}")]
    [InlineData("User.Age$")]
    [InlineData("User.Age@")]
    [InlineData("User.Age!")]
    [InlineData("User.Age?")]
    [InlineData("User.Age%")]
    [InlineData("User.Age&")]
    [InlineData("User.Age*")]
    [InlineData("User.Age+")]
    [InlineData("User.Age-")]
    [InlineData("User.Age/")]
    [InlineData("User.Age\\")]
    [InlineData("User.Age=")]
    [InlineData("User.Age|")]
    [InlineData("User.Age^")]
    [InlineData("User.Age~")]
    [InlineData("User.Age`")]
    public void ValidateColumnName_ScriptTagsAndSpecialChars_ThrowsArgumentException(string maliciousColumn)
    {
        Action actEnumerable = () => SortParameters.ValidateColumnName(maliciousColumn, AllowedRoots);
        actEnumerable.Should().Throw<ArgumentException>();

        Action actSet = () => SortParameters.ValidateColumnName(maliciousColumn, (IReadOnlySet<string>)AllowedRootsSet);
        actSet.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ValidateColumnName_StringLengthExceeding200Chars_ThrowsArgumentException()
    {
        var long201 = "User." + new string('a', 196); // 201 chars
        var long500 = "User." + new string('a', 495); // 500 chars
        var long2000 = "User." + new string('a', 1995); // 2000 chars

        foreach (var longPayload in new[] { long201, long500, long2000 })
        {
            Action actEnumerable = () => SortParameters.ValidateColumnName(longPayload, AllowedRoots);
            actEnumerable.Should().Throw<ArgumentException>()
                .WithMessage("*exceeds the maximum allowed length of 200 characters*");

            Action actSet = () => SortParameters.ValidateColumnName(longPayload, (IReadOnlySet<string>)AllowedRootsSet);
            actSet.Should().Throw<ArgumentException>()
                .WithMessage("*exceeds the maximum allowed length of 200 characters*");
        }
    }

    [Fact]
    public void ValidateColumnName_AllowlistContainsMaliciousPayload_PayloadStillRejectedWithArgumentException()
    {
        var maliciousAllowed = new[] { "User.Age; DROP TABLE Users--", "User.<script>", new string('a', 201) };
        var maliciousSet = new HashSet<string>(maliciousAllowed, StringComparer.OrdinalIgnoreCase);

        foreach (var payload in maliciousAllowed)
        {
            Action act1 = () => SortParameters.ValidateColumnName(payload, maliciousAllowed);
            act1.Should().Throw<ArgumentException>();

            Action act2 = () => SortParameters.ValidateColumnName(payload, (IReadOnlySet<string>)maliciousSet);
            act2.Should().Throw<ArgumentException>();
        }
    }

    [Theory]
    [InlineData("User.Age")]
    [InlineData("User.Profile.Settings.Theme")]
    [InlineData("User.Address.PostalCode")]
    [InlineData("Customer.Orders.TotalAmount")]
    [InlineData("Account._Internal_Id")]
    public void ValidateColumnName_ValidNestedPropertiesUnderAllowedRoot_Succeeds(string validColumn)
    {
        Action actEnumerable = () => SortParameters.ValidateColumnName(validColumn, AllowedRoots);
        actEnumerable.Should().NotThrow();

        Action actSet = () => SortParameters.ValidateColumnName(validColumn, (IReadOnlySet<string>)AllowedRootsSet);
        actSet.Should().NotThrow();
    }

    [Fact]
    public void ValidateColumnName_Exact200CharsValidIdentifier_Succeeds()
    {
        // 200 chars valid identifier: "User." + 195 chars
        var exact200 = "User." + new string('a', 195);
        exact200.Length.Should().Be(200);

        Action actEnumerable = () => SortParameters.ValidateColumnName(exact200, AllowedRoots);
        actEnumerable.Should().NotThrow();
    }

    [Theory]
    [InlineData("Product.Price")]
    [InlineData("Order.Total")]
    [InlineData("Employee.Salary")]
    public void ValidateColumnName_ValidIdentifierNotInAllowlist_ThrowsInvalidOperationException(string unauthorizedColumn)
    {
        Action actEnumerable = () => SortParameters.ValidateColumnName(unauthorizedColumn, AllowedRoots);
        actEnumerable.Should().Throw<InvalidOperationException>()
            .WithMessage("*is not permitted*");

        Action actSet = () => SortParameters.ValidateColumnName(unauthorizedColumn, (IReadOnlySet<string>)AllowedRootsSet);
        actSet.Should().Throw<InvalidOperationException>()
            .WithMessage("*is not permitted*");
    }
}
