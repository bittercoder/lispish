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

        public ILispishHost Host => throw NoEvaluator();

        public AssemblyLoadContextKind DefaultAssemblyLoadContext
        {
            get => throw NoEvaluator();
            set => throw NoEvaluator();
        }

        public void Function(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc) =>
            throw NoEvaluator();

        public void AsyncFunction(
            string name, Func<IReadOnlyList<SExprBase>, Task<SExprBase>> body, string signature, string doc) =>
            throw NoEvaluator();

        public void Source(string fileName, string text) => throw NoEvaluator();

        private static NotSupportedException NoEvaluator() =>
            new("an extension that is part of the language adds forms alone");
    }
}
