// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public sealed class Gate2Challenger2FilterParityRegressionTests
{
    private sealed class SampleEntity
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public int Age { get; set; }
    }

    [Theory]
    [InlineData("name~=Ali")]
    [InlineData("name^=A")]
    [InlineData("name$=e")]
    [InlineData("!name~=Ali")]
    public void FilterExpression_StringOperators_OnNullStringProperty_DoNotThrowNullReferenceException(string filter)
    {
        var items = new[]
        {
            new SampleEntity { Id = 1, Name = "Alice", Age = 30 },
            new SampleEntity { Id = 2, Name = null, Age = 20 }
        };

        var expr = FilterExpression.Build<SampleEntity>(FilterParameters.From(filter));
        expr.Should().NotBeNull();

        var compiled = expr!.Compile();
        Action act = () => _ = items.Where(compiled).ToList();
        act.Should().NotThrow();
    }

    [Fact]
    public void FilterExpression_StringOperatorOnIntPropertyWithNonNumericValue_MatchesGeneratorNullClause()
    {
        var expr = FilterExpression.Build<SampleEntity>(FilterParameters.From("age~=notanumber"));
        expr.Should().BeNull();
    }
}
