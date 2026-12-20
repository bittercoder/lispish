using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DefInterfaceTests
{
    private const string TypeOf = "(define (type-of name) (.GetReturnType (.GetMethod name \"x\"))) ";

    private static Type Made(string source, string name)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(source);
        return Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes())
            .Last(t => t.Name == name);
    }

    [Fact]
    public void MethodsAreAbstract()
    {
        var type = Made("(definterface IGreets (Greet (this (name string)) string))", "IGreets");
        Assert.True(type.IsInterface);
        var method = type.GetMethod("Greet")!;
        Assert.True(method.IsAbstract);
        Assert.Equal(typeof(string), method.ReturnType);
        Assert.Equal("name", method.GetParameters().Single().Name);
    }

    [Fact]
    public void ABodyIsADefaultImplementation() =>
        Assert.False(Made("(definterface IDefaulted (Hello (this) string \"hi\"))", "IDefaulted")
            .GetMethod("Hello")!.IsAbstract);

    [Fact]
    public void PropertiesAndEvents()
    {
        var type = Made("""
            (definterface INamedThing
              (property Name string)
              (property Id int get)
              (event Changed System.EventHandler))
            """, "INamedThing");
        Assert.True(type.GetProperty("Name")!.CanWrite);
        Assert.False(type.GetProperty("Id")!.CanWrite);
        Assert.Equal(typeof(EventHandler), type.GetEvent("Changed")!.EventHandlerType);
    }

    [Fact]
    public void GenericInterfacesAndMethods()
    {
        var type = Made("""
            (definterface IRepo<T>
              (All (this) System.Collections.Generic.List<T>)
              (As<U> (this (item T)) U))
            """, "IRepo`1");
        Assert.True(type.IsGenericTypeDefinition);
        Assert.True(type.GetMethod("As")!.IsGenericMethodDefinition);
    }

    [Fact]
    public void ExtendsAttributesAndSelfReferences()
    {
        var type = Made("""
            (definterface INode
              (:attributes (Obsolete "n"))
              (:extends System.IDisposable)
              (Next (this) INode))
            """, "INode");
        Assert.Contains(typeof(IDisposable), type.GetInterfaces());
        Assert.Equal(type, type.GetMethod("Next")!.ReturnType);
        Assert.NotEmpty(type.GetCustomAttributes(typeof(ObsoleteAttribute), false));
    }

    [Fact]
    public void StaticMembers() =>
        Assert.Equal("3", Eval("(definterface IStatics (static Three () int 3)) (IStatics:Three)"));

    [Theory]
    [InlineData("(definterface 1)", "definterface expects (definterface Name member...)")]
    [InlineData("(definterface I (A (this) Nope))", "definterface: unknown type Nope")]
    [InlineData("(definterface I (wat))", "definterface: unknown member (wat)")]
    [InlineData("(definterface I (:extends string))", "definterface: System.String is not an interface")]
    [InlineData("(definterface I (A () int))", "definterface: A needs a parameter for the object itself")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
