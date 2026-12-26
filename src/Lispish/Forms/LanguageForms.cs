namespace Lispish;

/// <summary>
/// The forms of the language: those of <see cref="BuiltInForms"/>, and those of the extensions that are part of it.
/// </summary>
internal static class LanguageForms
{
    public static BuiltInForm[] All()
    {
        var collected = new Collector();
        new DotNetExtension().Register(collected);
        var added = collected.Forms.ToDictionary(form => form.Name);
        BuiltInForm[] all = BuiltInForms.All(name => added[name]);
        // One that was added and given no place would otherwise be missing without a word.
        return [.. all, .. collected.Forms.Except(all)];
    }

    // The language's forms are made before there is any evaluator, so an extension of the language adds forms alone.
    private sealed class Collector : ILispishRegistrar
    {
        public List<BuiltInForm> Forms { get; } = [];

        public void Form(Form form) => Forms.Add((BuiltInForm)form);

        public ILispishHost Host => NoEvaluator<ILispishHost>();

        public AssemblyLoadContextKind DefaultAssemblyLoadContext
        {
            get => NoEvaluator<AssemblyLoadContextKind>();
            set => NoEvaluator<object>();
        }

        public void Function(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc) =>
            NoEvaluator<object>();

        public void AsyncFunction(
            string name, Func<IReadOnlyList<SExprBase>, Task<SExprBase>> body, string signature, string doc) =>
            NoEvaluator<object>();

        public void Source(string fileName, string text) => NoEvaluator<object>();

        // A mistake in Lispish itself, which no program can cause.
        private static T NoEvaluator<T>()
        {
            NativeForms.Refuse("an extension that is part of the language adds forms alone");
            return default!;
        }
    }
}
