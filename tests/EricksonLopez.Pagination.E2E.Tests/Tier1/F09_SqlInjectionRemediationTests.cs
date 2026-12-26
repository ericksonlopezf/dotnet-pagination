// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F09 — SQL Injection Remediation.
/// </summary>
public class F09_SqlInjectionRemediationTests
{
    [Theory]
    [InlineData("Id; DROP TABLE Users;--")]
    [InlineData("Name; EXEC xp_cmdshell('whoami');--")]
    [InlineData("Price--")]
    [InlineData("Id/*comment*/")]
    [InlineData("Age UNION SELECT 1, 2, 3")]
    [InlineData("1=1")]
    [InlineData("Id OR 1=1")]
    public void F09_01_SqlInjectionVectors_ThrowArgumentException(string maliciousColumn)
    {
        var act = () => SortParameters.ValidateColumnName(maliciousColumn);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("Id")]
    [InlineData("CreatedAt")]
    [InlineData("user_id")]
    [InlineData("Order.TotalAmount")]
    [InlineData("Customer.Address.ZipCode")]
    public void F09_02_ValidColumnNames_PassValidation(string validColumn)
    {
        var act = () => SortParameters.ValidateColumnName(validColumn);
        act.Should().NotThrow();
    }

    [Fact]
    public void F09_03_Allowlist_EnforcesStrictMembership()
    {
        var allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Id", "CreatedAt", "Status" };

        // Permitted
        SortParameters.ValidateColumnName("Id", allowlist);
        SortParameters.ValidateColumnName("createdat", allowlist);

        // Not in allowlist
        var act = () => SortParameters.ValidateColumnName("CreditCardNumber", allowlist);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*not permitted*");
    }

    [Fact]
    public void F09_04_Allowlist_ValidatesSyntaxBeforeAllowlistCheck()
    {
        // Malicious input disguised as allowlist item
        var allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Id", "Status" };

        var act = () => SortParameters.ValidateColumnName("Id; DROP TABLE Orders;--", allowlist);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null!)]
    public void F09_05_NullOrWhitespace_ThrowsArgumentException(string? invalidColumn)
    {
        var act = () => SortParameters.ValidateColumnName(invalidColumn!);
        act.Should().Throw<ArgumentException>();
    }
}
