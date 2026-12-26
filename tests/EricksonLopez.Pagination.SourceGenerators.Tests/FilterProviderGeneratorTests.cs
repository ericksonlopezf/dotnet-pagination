// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace EricksonLopez.Pagination.SourceGenerators.Tests;

public class FilterProviderGeneratorTests
{
    private static CSharpCompilation CreateCompilation(string source)
    {
        var normalizedSource = source;
        if (!normalizedSource.Contains("using System;", StringComparison.Ordinal))
        {
            normalizedSource = "using System;\nusing EricksonLopez.Pagination.Abstractions;\n" + normalizedSource;
        }
        var syntaxTree = CSharpSyntaxTree.ParseText(normalizedSource);
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .Concat(new[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(IFilterProvider<>).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(GenerateFilterProviderAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(FilterExpressionExtensions).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location)
            });

        return CSharpCompilation.Create(
            "TestCompilation",
            new[] { syntaxTree },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Fact]
    public void Generator_GeneratesFilterProvider_ForDecoratedClass_AllTypes()
    {
        var userSource = @"

namespace TestNamespace;

[EricksonLopez.Pagination.Abstractions.GenerateFilterProviderAttribute]
public class ComprehensiveEntity
{
    public int IntProp { get; set; }
    public long LongProp { get; set; }
    public double DoubleProp { get; set; }
    public decimal DecimalProp { get; set; }
    public string StringProp { get; set; } = string.Empty;
    public bool BoolProp { get; set; }
    public Guid GuidProp { get; set; }
    public DateTime DateTimeProp { get; set; }
    public System.DateTimeOffset DateTimeOffsetProp { get; set; }
    public TimeSpan UnsupportedProp { get; set; }

    // Ignored members
    public static int StaticProp { get; set; }
    private int PrivateProp { get; set; }
    public int WriteOnlyProp { set { } }
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var errors = outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        errors.Should().BeEmpty();

        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);

        var generatedSource = runResult.GeneratedTrees[0].ToString();
        generatedSource.Should().Contain("public sealed class ComprehensiveEntityFilterProvider : global::EricksonLopez.Pagination.Abstractions.IFilterProvider<global::TestNamespace.ComprehensiveEntity>");
        generatedSource.Should().Contain("IntProp");
        generatedSource.Should().Contain("LongProp");
        generatedSource.Should().Contain("DoubleProp");
        generatedSource.Should().Contain("DecimalProp");
        generatedSource.Should().Contain("StringProp");
        generatedSource.Should().Contain("BoolProp");
        generatedSource.Should().Contain("GuidProp");
        generatedSource.Should().Contain("DateTimeProp");
        generatedSource.Should().Contain("DateTimeOffsetProp");
        generatedSource.Should().NotContain("StaticProp");
        generatedSource.Should().NotContain("PrivateProp");
        generatedSource.Should().NotContain("WriteOnlyProp");
    }

    [Fact]
    public void Generator_GeneratesFilterProvider_ForGlobalNamespaceClass()
    {
        var userSource = @"

[GenerateFilterProvider]
public class GlobalEntity
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var errors = outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        errors.Should().BeEmpty();

        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);
        var generatedSource = runResult.GeneratedTrees[0].ToString();
        generatedSource.Should().Contain("namespace EricksonLopez.Pagination.Generated");
    }

    [Fact]
    public void Generator_MultipleClasses_GeneratesDistinctProviders()
    {
        var userSource = @"

namespace TestNamespace;

[GenerateFilterProvider]
public class Order
{
    public int OrderId { get; set; }
}

[GenerateFilterProviderAttribute]
public class Customer
{
    public string Name { get; set; } = string.Empty;
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var errors = outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        errors.Should().BeEmpty();

        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(2);
    }

    [Fact]
    public void Generator_NoDecoratedClasses_EmitsNoFiles()
    {
        var userSource = @"
namespace TestNamespace;

public class PlainProduct
{
    public int Id { get; set; }
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().BeEmpty();
    }

    [Fact]
    public void Generator_OtherAttribute_DoesNotTriggerGeneration()
    {
        var userSource = @"

namespace TestNamespace;

[Serializable]
public class PlainOrder
{
    public int Id { get; set; }
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().BeEmpty();
    }

    [Fact]
    public void Generator_ShortAttributeName_GeneratesFilterProvider()
    {
        var userSource = @"

namespace TestNamespace;

[GenerateFilterProvider]
public class ShortAttrEntity
{
    public int Id { get; set; }
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);
    }

    [Fact]
    public void Generator_AttributeSuffix_GeneratesFilterProvider()
    {
        var userSource = @"

namespace TestNamespace;

[GenerateFilterProviderAttribute]
public class AttrSuffixEntity
{
    public string Name { get; set; } = string.Empty;
}
";

        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);
    }

    [Fact]
    public void Generator_NestedNamespace_ProducesCorrectHintNameAndNamespace()
    {
        var userSource = @"

namespace My.Deep.Nested.Namespace;

[GenerateFilterProvider]
public class NestedProduct
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
";
        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);

        var tree = runResult.GeneratedTrees[0];
        tree.FilePath.Should().EndWith("My_Deep_Nested_Namespace_NestedProduct_FilterProvider.g.cs");

        var source = tree.ToString();
        source.Should().Contain("namespace My.Deep.Nested.Namespace.Generated");
        source.Should().Contain("public sealed class NestedProductFilterProvider : global::EricksonLopez.Pagination.Abstractions.IFilterProvider<global::My.Deep.Nested.Namespace.NestedProduct>");
    }

    [Fact]
    public void Generator_GlobalNamespace_ProducesCorrectHintName()
    {
        var userSource = @"

[GenerateFilterProvider]
public class GlobalItem
{
    public int Id { get; set; }
}
";
        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().HaveCount(1);

        var tree = runResult.GeneratedTrees[0];
        tree.FilePath.Should().EndWith("GlobalItem_FilterProvider.g.cs");
    }

    [Fact]
    public void Generator_ClassWithUnrelatedAttribute_GeneratesNothing()
    {
        var userSource = @"

[System.Serializable]
public class UnrelatedClass
{
    public int Id { get; set; }
}
";
        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().BeEmpty();
    }

    [Fact]
    public void Generator_ClassWithSameNameAttributeDifferentNamespace_GeneratesNothing()
    {
        var userSource = @"
namespace Custom
{
    public class GenerateFilterProviderAttribute : System.Attribute {}
}

namespace App
{
    using Custom;

    [GenerateFilterProvider]
    public class DifferentNamespaceItem
    {
        public int Id { get; set; }
    }
}
";
        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().BeEmpty();
    }

    [Fact]
    public void Generator_ClassWithMultipleAttributes_SkipsNonMatchingAttributes()
    {
        var userSource = @"
namespace App
{
    [System.Obsolete]
    [EricksonLopez.Pagination.Abstractions.GenerateFilterProviderAttribute]
    public class MultiAttributeItem
    {
        public int Id { get; set; }
    }
}
";
        var compilation = CreateCompilation(userSource);
        var generator = new FilterProviderGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        var runResult = driver.GetRunResult();
        runResult.GeneratedTrees.Should().NotBeEmpty();
    }

    [Fact]
    public void Generator_IncrementalCaching_ProducesCachedOutputOnUnrelatedEdit()
    {
        var userSource = @"
namespace CacheTest;

[GenerateFilterProvider]
public class CacheEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
";
        var normalized = "using System;\nusing EricksonLopez.Pagination.Abstractions;\n" + userSource;
        var tree1 = CSharpSyntaxTree.ParseText(normalized);
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .Concat(new[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(IFilterProvider<>).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(GenerateFilterProviderAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(FilterExpressionExtensions).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(System.Linq.Expressions.Expression).Assembly.Location)
            });

        var comp1 = CSharpCompilation.Create("CacheTestAsm", new[] { tree1 }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new FilterProviderGenerator().AsSourceGenerator() },
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(comp1);
        var run1 = driver.GetRunResult().Results[0];
        run1.TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs)
            .Should().Contain(o => o.Reason == IncrementalStepRunReason.New);

        var tree2 = CSharpSyntaxTree.ParseText(normalized + "\n// Unrelated comment\npublic class Unrelated { public int Z { get; set; } }");
        var comp2 = comp1.ReplaceSyntaxTree(tree1, tree2);

        driver = driver.RunGenerators(comp2);
        var run2 = driver.GetRunResult().Results[0];
        var reasons = run2.TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        reasons.Should().NotBeEmpty();
        reasons.Should().OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void Generator_SupportsNestedAndGenericTypes_AndGeneratedAttributes()
    {
        var userSource = @"
namespace ComplexTypes;

public class OuterA
{
    [GenerateFilterProvider]
    public class Item
    {
        public int Id { get; set; }
    }
}

public class OuterB
{
    [GenerateFilterProvider]
    public class Item
    {
        public string Title { get; set; } = string.Empty;
    }
}

[GenerateFilterProvider]
public class Box<T> where T : class, new()
{
    public int Code { get; set; }
    public string Label { get; set; } = string.Empty;
}
";
        var compilation = CreateCompilation(userSource);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var trees = driver.GetRunResult().GeneratedTrees;
        trees.Should().HaveCount(3);
        var allSources = string.Join("\n", trees.Select(t => t.ToString()));
        allSources.Should().Contain("OuterA_ItemFilterProvider");
        allSources.Should().Contain("OuterB_ItemFilterProvider");
        allSources.Should().Contain("BoxFilterProvider<T>");
        allSources.Should().Contain("where T : class, new()");
        allSources.Should().Contain("[global::System.CodeDom.Compiler.GeneratedCodeAttribute");
        allSources.Should().Contain("[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]");
    }

    [Fact]
    public void Generator_SupportsNestedInsideGenericEnclosingType_AndCompilesCleanly()
    {
        var userSource = @"
namespace GenericEnclosing;

public class Outer<TOuter> where TOuter : class, new()
{
    [GenerateFilterProvider]
    public class Inner
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    [GenerateFilterProvider]
    public class InnerGeneric<TInner> where TInner : struct
    {
        public int Score { get; set; }
    }
}
";
        var compilation = CreateCompilation(userSource);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        using var ms = new System.IO.MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue(string.Join("; ", emitResult.Diagnostics));

        var trees = driver.GetRunResult().GeneratedTrees;
        trees.Should().HaveCount(2);
        var allSources = string.Join("\n", trees.Select(t => t.ToString()));
        allSources.Should().Contain("Outer_InnerFilterProvider<TOuter>");
        allSources.Should().Contain("where TOuter : class, new()");
        allSources.Should().Contain("Outer_InnerGenericFilterProvider<TOuter, TInner>");
        allSources.Should().Contain("where TInner : struct");

        var asm = Assembly.Load(ms.ToArray());
        var innerProvType = asm.GetType("GenericEnclosing.Generated.Outer_InnerFilterProvider`1")!.MakeGenericType(typeof(object));
        var innerProv = innerProvType.GetProperty("Instance")!.GetValue(null)!;
        var entityType = asm.GetType("GenericEnclosing.Outer`1+Inner")!.MakeGenericType(typeof(object));
        dynamic entity = Activator.CreateInstance(entityType)!;
        entity.Id = 7;
        entity.Name = "Enclosing";
        var expr = (System.Linq.Expressions.LambdaExpression?)innerProvType.GetMethod("Build")!.Invoke(innerProv, new object[] { FilterParameters.From("Id=7,Name=Enclosing") });
        ((bool)expr!.Compile().DynamicInvoke((object)entity)!).Should().BeTrue();
    }

    [Fact]
    public void Generator_CompiledProvider_HasFullSemanticParity_WithFilterExpression()
    {
        var userSource = @"
namespace SemanticParity;

[Flags]
public enum AccessFlags
{
    None = 0,
    Read = 1,
    Write = 2
}

public enum StatusKind
{
    Pending = 0,
    Active = 1
}

public class BaseRecord
{
    public int BaseId { get; set; }
}

public class CategoryInfo
{
    [Filterable]
    public string Title { get; set; } = string.Empty;
}

[GenerateFilterProvider]
public class ParityItem : BaseRecord
{
    public string? Name { get; set; }
    public int? NullableCount { get; set; }
    public double Score { get; set; }
    public decimal Price { get; set; }
    public float Ratio { get; set; }
    public short SmallNum { get; set; }
    public byte ByteNum { get; set; }
    public bool IsActive { get; set; }
    public Guid ExternalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateOnly BirthDate { get; set; }
    public TimeOnly AlarmTime { get; set; }
    public TimeSpan Duration { get; set; }
    public StatusKind Status { get; set; }
    public AccessFlags Flags { get; set; }
}

[GenerateFilterProvider]
public class FilterableEntity
{
    [Filterable(Name = ""alias_name"")]
    public string DisplayName { get; set; } = string.Empty;

    [Filterable]
    public CategoryInfo Category { get; set; } = new();

    public string Secret { get; set; } = string.Empty;
}
";
        var compilation = CreateCompilation(userSource);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new FilterProviderGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        diagnostics.Should().BeEmpty();
        outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        using var ms = new System.IO.MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue(string.Join("; ", emitResult.Diagnostics));

        var asm = Assembly.Load(ms.ToArray());
        var itemType = asm.GetType("SemanticParity.ParityItem")!;
        var providerType = asm.GetType("SemanticParity.Generated.ParityItemFilterProvider")!;
        var provider = providerType.GetProperty("Instance")!.GetValue(null)!;
        var buildMethod = providerType.GetMethod("Build")!;

        object MakeItem(Action<dynamic> init)
        {
            dynamic obj = Activator.CreateInstance(itemType)!;
            init(obj);
            return obj;
        }

        bool Eval(object prov, FilterParameters fp, object entity)
        {
            var expr = (System.Linq.Expressions.LambdaExpression?)buildMethod.Invoke(prov, new object[] { fp });
            expr.Should().NotBeNull();
            return (bool)expr!.Compile().DynamicInvoke(entity)!;
        }

        // 1. Comma (AND) vs Pipe (OR) precedence + != inside value
        var alice = MakeItem(x => { x.BaseId = 1; x.Name = "a!=b"; x.IsActive = true; });
        var bob = MakeItem(x => { x.BaseId = 2; x.Name = "Bob"; x.IsActive = true; });
        var charlie = MakeItem(x => { x.BaseId = 2; x.Name = "Bob"; x.IsActive = false; });

        var precFilter = FilterParameters.From("Name=a!=b|Name=Bob,IsActive=true");
        Eval(provider, precFilter, alice).Should().BeTrue();
        Eval(provider, precFilter, bob).Should().BeTrue();
        Eval(provider, precFilter, charlie).Should().BeFalse();

        // 2. Quoted values, escaped quotes, and %7C pipe unescaping
        var pipeEntity = MakeItem(x => { x.Name = "Val|\"1\""; });
        Eval(provider, FilterParameters.From("Name=\"Val%7C\\\"1\\\"\""), pipeEntity).Should().BeTrue();

        // 3. String operators (~=, ^=, $=), negation (!), null token, and Nullable<T>
        var nullEntity = MakeItem(x => { x.Name = null; x.NullableCount = null; });
        var nonNullEntity = MakeItem(x => { x.Name = "HelloWorld"; x.NullableCount = 42; });
        Eval(provider, FilterParameters.From("Name=null,NullableCount=null"), nullEntity).Should().BeTrue();
        Eval(provider, FilterParameters.From("!Name=null,NullableCount>10"), nonNullEntity).Should().BeTrue();
        Eval(provider, FilterParameters.From("Name^=Hello,Name$=World,Name~=lloWo,!Name=Other"), nonNullEntity).Should().BeTrue();

        // 4. CultureInfo.InvariantCulture under comma-decimal current culture (de-DE)
        var prevCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var numEntity = MakeItem(x =>
            {
                x.Score = 12.5;
                x.Price = 99.95m;
                x.Ratio = 1.5f;
                x.SmallNum = (short)7;
                x.ByteNum = (byte)250;
                x.CreatedAt = new DateTime(2025, 1, 15, 10, 30, 0, DateTimeKind.Utc);
                x.UpdatedAt = new DateTimeOffset(2025, 1, 15, 10, 30, 0, TimeSpan.Zero);
                x.BirthDate = new DateOnly(1995, 5, 20);
                x.AlarmTime = new TimeOnly(8, 45, 0);
                x.Duration = TimeSpan.FromMinutes(90);
                x.ExternalId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            });

            var cultureFilter = FilterParameters.From(
                "Score>=12.5,Price=99.95,Ratio>1.2,SmallNum<=7,ByteNum=250," +
                "CreatedAt=2025-01-15T10:30:00Z,UpdatedAt=2025-01-15T10:30:00Z," +
                "BirthDate=1995-05-20,AlarmTime=08:45:00,Duration=01:30:00," +
                "ExternalId=11111111-1111-1111-1111-111111111111");
            Eval(provider, cultureFilter, numEntity).Should().BeTrue();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = prevCulture;
        }

        // 5. Enum + Flags validation (reject out-of-domain integer values)
        dynamic statusActive = Enum.Parse(asm.GetType("SemanticParity.StatusKind")!, "Active");
        dynamic flagsRw = Enum.ToObject(asm.GetType("SemanticParity.AccessFlags")!, 3);
        var enumEntity = MakeItem(x => { x.Status = statusActive; x.Flags = flagsRw; });
        Eval(provider, FilterParameters.From("Status=active,Flags=3"), enumEntity).Should().BeTrue();
        Eval(provider, FilterParameters.From("Status=Pending|Status=Active"), enumEntity).Should().BeTrue();

        Action invalidEnum = () => buildMethod.Invoke(provider, new object[] { FilterParameters.From("Status=999") });
        invalidEnum.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        Action invalidFlags = () => buildMethod.Invoke(provider, new object[] { FilterParameters.From("Flags=8") });
        invalidFlags.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // 6. [Filterable] enforcement, alias resolution, nested properties, and DoS limits
        var filterableType = asm.GetType("SemanticParity.FilterableEntity")!;
        var filterableProviderType = asm.GetType("SemanticParity.Generated.FilterableEntityFilterProvider")!;
        var filterableProvider = filterableProviderType.GetProperty("Instance")!.GetValue(null)!;
        var filterableBuild = filterableProviderType.GetMethod("Build")!;

        dynamic fItem = Activator.CreateInstance(filterableType)!;
        fItem.DisplayName = "Shown";
        fItem.Category.Title = "Books";
        var aliasExpr = (System.Linq.Expressions.LambdaExpression?)filterableBuild.Invoke(
            filterableProvider, new object[] { FilterParameters.From("alias_name=Shown,Category.Title=Books") });
        ((bool)aliasExpr!.Compile().DynamicInvoke((object)fItem)!).Should().BeTrue();

        Action disallowedProp = () => filterableBuild.Invoke(filterableProvider, new object[] { FilterParameters.From("Secret=abc") });
        disallowedProp.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        var tooComplex = FilterParameters.From(string.Join(",", Enumerable.Range(1, 21).Select(i => $"BaseId={i}")));
        Action complexityExceed = () => buildMethod.Invoke(provider, new object[] { tooComplex });
        complexityExceed.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentOutOfRangeException>();

        Action unknownOp = () => buildMethod.Invoke(provider, new object[] { FilterParameters.From("BaseId??1") });
        unknownOp.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();

        // No-operator segment returns null (parity with FilterExpressionTests.Build_WithNoOperator_ReturnsNull)
        buildMethod.Invoke(provider, new object[] { FilterParameters.From("JustAFieldName") }).Should().BeNull();
    }
}


