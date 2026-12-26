namespace Lispish;

/// <summary>The special forms of the language, one of each, those of <see cref="DotNetExtension"/> among them.</summary>
internal static class BuiltInForms
{
    // The order is what completions and listings show. An extension's forms are put where they read best, by name.
    public static BuiltInForm[] All(Func<string, BuiltInForm> net) =>
    [
        new QuoteForm(), new QuasiquoteForm(), new UnquoteForm(), new UnquoteSplicingForm(), new DefineForm(),
        new DefmacroForm(), new MacroexpandOnceForm(), new MacroexpandForm(), new MacroexpandAllForm(),
        new DefrecordForm(), new DefexceptionForm(), new DefclassForm(), new DefinterfaceForm(),
        new ReifyForm(), new BaseForm(), new RaiseEventForm(), new DefgenericForm(), new DefmethodForm(),
        new DefprotocolForm(), new ExtendForm(), new LambdaForm(), new AsyncLambdaForm(), new AwaitForm(),
        net("reflect"), net("namespaces"), net("types"), new NamesForm(), new ModulesForm(),
        new LazySeqForm(), net("new"), new MutableDictForm(), new MutableSetForm(), new SetForm(),
        net("add!"), net("remove!"), net("cast"), net("as"), net("typeof"),
        new DefunionTypesForm(), new TryForm(), new ThrowForm(), new RaiseErrorForm(), new CheckOnErrorForm(),
        new UsingForm(), net("import"), new RequireForm(), new ModuleForm(), new NeedsForm(), new IfForm(),
        new LetForm(), new CondForm(), new AndForm(), new OrForm(), new DoForm()
    ];
}
