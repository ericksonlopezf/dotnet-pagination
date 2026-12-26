// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Abstractions.Tests;

public class FilterableAttributeTests
{
    [Fact]
    public void ConstructorsAndProperties_AllVariations_SetAndGet()
    {
        // Parameterless
        var attr1 = new FilterableAttribute();
        attr1.Name.Should().BeNull();

        // String name
        var attr2 = new FilterableAttribute("custom_alias");
        attr2.Name.Should().Be("custom_alias");

        // Null string
        var attr3 = new FilterableAttribute(null);
        attr3.Name.Should().BeNull();

        // Empty string
        var attr4 = new FilterableAttribute("");
        attr4.Name.Should().Be("");

        // Property setter
        attr1.Name = "modified";
        attr1.Name.Should().Be("modified");
        attr1.Name = null;
        attr1.Name.Should().BeNull();
    }

    [Fact]
    public void AttributeUsage_Metadata_EnforcesTargetsAndInheritance()
    {
        var usage = (AttributeUsageAttribute)typeof(FilterableAttribute)
            .GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Single();

        usage.ValidOn.Should().Be(AttributeTargets.Property);
        usage.Inherited.Should().BeTrue();
        usage.AllowMultiple.Should().BeFalse();
    }
}
