namespace Lispish;

/// <summary>The special forms of the language, one of each.</summary>
internal static class BuiltInForms
{
    // The order is what completions and listings show.
    public static BuiltInForm[] All() =>
    [
        new QuoteForm(), new QuasiquoteForm(), new UnquoteForm(), new UnquoteSplicingForm(), new DefForm(), new DefnForm(isAsync: false), new DefnForm(isAsync: true), new DefineForm(),
        new DeclareForm(), new DefmacroForm(), new MacroexpandOnceForm(), new MacroexpandForm(), new MacroexpandAllForm(),
        new DefrecordForm(), new DefexceptionForm(), new DefenumForm(), new DeftypeForm(), new DeclareDotnetForm(), new DeclareDotnetAssemblyForm(), new DefconstraintForm(), new DefconversionForm(), new DefmetaForm(), new MetaForm(), new MetaOfForm(), new DefclassForm(), new DefinterfaceForm(),
        new ReifyForm(), new BaseForm(), new RaiseEventForm(), new DefgenericForm(), new DefmethodForm(),
        new DefprotocolForm(), new ExtendForm(), new FnForm(), new FnAsyncForm(), new LambdaForm(), new AsyncLambdaForm(), new AwaitForm(),
        new ReflectForm(), new NamespacesForm(), new TypesForm(), new ValuesOfForm(), new ExpectForm(), new MatchesForm(), new ExplainForm(), new FitsForm(), new CheckForm(), new InferForm(), new UnknownsForm(), new LanguageForm(), new StrictForm(), new StrictCheckForm(), new NamesForm(), new ModulesForm(),
        new LazySeqForm(), new NewForm(), new MutableDictForm(), new MutableSetForm(), new SetForm(),
        new AddHandlerForm(), new RemoveHandlerForm(), new CastForm(), new AsForm(), new TypeOfForm(),
        new DefunionTypesForm(), new TryForm(), new ThrowForm(), new RaiseErrorForm(), new CheckOnErrorForm(),
        new UsingForm(), new ImportForm(), new RequireForm(), new ModuleForm(), new NeedsForm(), new IfForm(),
        new DosyncForm(), new LetForm(), new CondForm(), new AndForm(), new OrForm(), new DoForm(), new RecurForm()
    ];
}
