using CxCompiler.Model.Errors;
using CxCompiler.Model.Project;
using CxCompiler.Model.Types;
using CxCompiler.OutputGenerators;
using CxCompiler.Semantics;

namespace CxCompiler.Tests;

public sealed class VirtualDispatchTests
{
    [Fact]
    public void AssignsStableSlotsAndReplacesOverrides()
    {
        var project = CreateProject("""
            public class Parent {
                public virtual int First() { return 1; }
                public virtual int Second() { return 2; }
            }
            public class Child : Parent {
                public override int First() { return 3; }
            }
            """);

        new SemanticBinder().Bind(project);

        var types = project.CompilationContexts.Single().DeclarationScope.Declarations
            .OfType<ClassDeclaration>()
            .ToDictionary(type => type.Name);
        Assert.Equal([1, 2, 3, 4, 5], types["Parent"].VirtualMethodSlots.Select(slot => slot.Index));
        Assert.Equal("Child", types["Child"].VirtualMethodSlots.Single(slot =>
                slot.Contract.Name == "First")
            .Implementation!.ParentClassDeclaration!.Name);
        Assert.Equal("Parent", types["Child"].VirtualMethodSlots.Single(slot =>
                slot.Contract.Name == "Second")
            .Implementation!.ParentClassDeclaration!.Name);
    }

    [Fact]
    public void EmitsVTablesVirtualCallsAndBaseUpcasts()
    {
        var project = CreateProject("""
            public class Parent {
                public virtual int Value() { return 1; }
                public constructor() {}
            }
            public class Child : Parent {
                public override int Value() { return 7; }
                public constructor() {}
            }
            public static class Program {
                public static int Read(Parent value) { return value.Value(); }
                public static int Main() {
                    Parent value = new Child();
                    return Read(value);
                }
            }
            """);
        new SemanticBinder().Bind(project);

        var (_, source) = GenerateOutput(project);

        Assert.Contains("CX_VTABLE_ENTRY(unnamed_Parent_Value)", source);
        Assert.Contains("CX_VTABLE_ENTRY(unnamed_Child_Value)", source);
        Assert.Contains("CX_GET_VTABLE(value))[4]", source);
        Assert.Contains("unnamed_Parent* value;", source);
        Assert.Contains("cx_gc_store_reference((cx_ptr*)&(value)", source);
        Assert.Contains("unnamed_Parent*)(", source);

        var parentVTable = source.IndexOf(
            "CX_BEGIN_VTABLE_DEF(unnamed_Parent)", StringComparison.Ordinal);
        var warningGuard = source.LastIndexOf(
            "#if defined(_MSC_VER) && defined(CX_DYNAMIC_MODULE)",
            parentVTable, StringComparison.Ordinal);
        var warningDisable = source.IndexOf(
            "#pragma warning(disable:4232)", warningGuard, StringComparison.Ordinal);
        var vTableEnd = source.IndexOf(
            "CX_END_VTABLE_DEF;", parentVTable, StringComparison.Ordinal);
        var warningRestore = source.IndexOf(
            "#pragma warning(pop)", vTableEnd, StringComparison.Ordinal);

        Assert.True(parentVTable >= 0);
        Assert.True(warningGuard >= 0 && warningGuard < parentVTable);
        Assert.True(warningDisable > warningGuard && warningDisable < parentVTable);
        Assert.True(vTableEnd < warningRestore);
    }

    [Fact]
    public void VirtualPropertyAccessorsReceiveSlotsAndDispatchThroughBaseTypes()
    {
        var project = CreateProject("""
            public class Parent {
                public virtual int First { get { return 1; } }
                public virtual int Second { get { return 2; } }
                public constructor() {}
            }
            public class Child : Parent {
                public override int First { get { return 3; } }
                public override int Second { get { return 4; } }
                public constructor() {}
            }
            public static class Program {
                public static int Read(Parent value) { return value.First + value.Second; }
            }
            """);
        new SemanticBinder().Bind(project);

        var types = project.CompilationContexts.Single().DeclarationScope.Declarations
            .OfType<ClassDeclaration>()
            .ToDictionary(type => type.Name);
        var parentSlots = types["Parent"].VirtualMethodSlots
            .Where(slot => slot.Contract.AssociatedProperty is not null)
            .ToArray();
        Assert.Equal(["First", "Second"], parentSlots
            .Select(slot => slot.Contract.AssociatedProperty!.Name));
        Assert.Equal(2, parentSlots.Select(slot => slot.Index).Distinct().Count());
        Assert.All(parentSlots, slot => Assert.Equal("Child",
            types["Child"].VirtualMethodSlots.Single(childSlot =>
                    childSlot.Index == slot.Index)
                .Implementation!.ParentClassDeclaration!.Name));

        var (_, source) = GenerateOutput(project);
        Assert.Contains("CX_VTABLE_ENTRY(unnamed_Parent_First___get)", source);
        Assert.Contains("CX_VTABLE_ENTRY(unnamed_Child_First___get)", source);
        Assert.Contains("CX_GET_VTABLE(", source);
    }

    [Fact]
    public void AllowsImplicitImplementationOfAbstractFunction()
    {
        var project = CreateProject("""
            public abstract class Parent {
                public abstract int Value();
            }
            public class Child : Parent {
                public int Value() { return 5; }
            }
            """);

        new SemanticBinder().Bind(project);

        var child = project.CompilationContexts.Single().DeclarationScope.Declarations
            .OfType<ClassDeclaration>()
            .Single(type => type.Name == "Child");
        Assert.Equal("Child", child.VirtualMethodSlots.Single(slot =>
                slot.Contract.Name == "Value")
            .Implementation!.ParentClassDeclaration!.Name);
    }

    [Theory]
    [InlineData(
        "public class Parent { public int Value() { return 1; } } public class Child : Parent { public override int Value() { return 2; } }",
        "no matching virtual function")]
    [InlineData(
        "public class Parent { public virtual int Value() { return 1; } } public class Child : Parent { public override final int Value() { return 2; } } public class Grandchild : Child { public override int Value() { return 3; } }",
        "final function")]
    [InlineData(
        "public abstract class Parent { public abstract int Value(); } public class Child : Parent {}",
        "does not implement abstract function")]
    [InlineData(
        "public abstract class Parent { public abstract int Value() { return 1; } }",
        "cannot have a body")]
    public void RejectsInvalidVirtualContracts(string source, string expectedMessage)
    {
        var exception = Assert.Throws<CompilationErrorException>(
            () => new SemanticBinder().Bind(CreateProject(source)));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidOverrideShowsCandidateAndSourceLocation()
    {
        var exception = Assert.Throws<CompilationErrorException>(() => new SemanticBinder().Bind(
            CreateProject("""
                public class Parent { public virtual int Value(int value) { return value; } }
                public class Child : Parent { public override int Value(string value) { return 2; } }
                """)));

        Assert.Contains("test.cx(2,", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Candidates:", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Value(", exception.Message, StringComparison.Ordinal);
    }

    private static CxProject CreateProject(string source)
    {
        var project = CxProject.CreateDefaultApplicationProject();
        project.AddCompilationContext(CompilerTestHelper.Parse(source));
        return project;
    }

    private static (string Header, string Source) GenerateOutput(CxProject project)
    {
        var outputDirectory = Path.Combine(
            Path.GetTempPath(),
            $"cxc-tests-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(outputDirectory);
            CCodeOutputGenerator.GenerateOutput(
                project,
                Path.Combine(outputDirectory, "Virtual.cx"));
            return (
                File.ReadAllText(Path.Combine(outputDirectory, "unnamed.h")),
                File.ReadAllText(Path.Combine(outputDirectory, "unnamed.c")));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }
}
