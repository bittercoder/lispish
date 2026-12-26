namespace Lispish.Tests;

// The extensions that the packages of LibraryFixture name. They are in the test assembly, which is what names them.

public sealed class GreetingExtension : ILispishExtension
{
    public string Name => "acme.greeting";

    public void Register(LispishRegistrar lispish) => lispish.Function(
        "acme-greet", args => new StringValue($"hello {((StringValue)args[0]).Value}"), "name", "Greets.");
}

public sealed class ReservedFunctionExtension : ILispishExtension
{
    public string Name => "acme.taking";

    public void Register(LispishRegistrar lispish) =>
        lispish.Function("lispish.mine", _ => NilValue.Instance, "", "Takes a name.");
}

public sealed class ReservedSourceExtension : ILispishExtension
{
    public string Name => "acme.writing";

    public void Register(LispishRegistrar lispish) => lispish.Source("taking.lsp", "(define lispish.mine 1)");
}

public sealed class ReservedNameExtension : ILispishExtension
{
    public string Name => "lispish.mine";

    public void Register(LispishRegistrar lispish)
    {
    }
}

public sealed class ReservedModuleExtension : ILispishExtension
{
    public string Name => "acme.declaring";

    public void Register(LispishRegistrar lispish) => lispish.Source("m.lsp", "(module lispish.mine (export))");
}

public sealed class FailingExtension : ILispishExtension
{
    public string Name => "acme.failing";

    public void Register(LispishRegistrar lispish) => lispish.Function("car", _ => NilValue.Instance, "", "Takes a name.");
}

public sealed class NotAnExtension;
