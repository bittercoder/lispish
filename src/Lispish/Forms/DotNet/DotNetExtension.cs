namespace Lispish;

/// <summary>
/// The forms for working with .NET, added as any extension adds forms. It is part of the language, so it is collected
/// once, into the forms that every evaluator and tool starts with, and is not given to one evaluator at a time.
/// </summary>
internal sealed class DotNetExtension : ILispishExtension
{
    public string Name => "dotnet";

    public void Register(ILispishRegistrar lispish)
    {
        lispish.Form(new NewForm());
        lispish.Form(new AddHandlerForm());
        lispish.Form(new RemoveHandlerForm());
        lispish.Form(new CastForm());
        lispish.Form(new AsForm());
        lispish.Form(new TypeOfForm());
        lispish.Form(new ReflectForm());
        lispish.Form(new NamespacesForm());
        lispish.Form(new TypesForm());
        lispish.Form(new ImportForm());
    }
}
