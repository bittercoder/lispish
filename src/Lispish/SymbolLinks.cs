namespace Lispish;

// What the evaluator keeps with a symbol, in the field that Symbol has for it.
internal static class SymbolLinks
{
    private sealed class TemplateLink(Environment home) : ICopiedLink
    {
        public readonly Environment Home = home;
        public WeakReference<Cell>? Cell;

        public object Copy() => new TemplateLink(Home);
    }

    extension(Symbol symbol)
    {
        // Held weakly, as the symbols of the core library outlive the evaluators that run them, and a binding leads to
        // its evaluator.
        internal Cell? GlobalCell
        {
            get => (symbol.Link as WeakReference<Cell> ?? (symbol.Link as TemplateLink)?.Cell) is { } held
                   && held.TryGetTarget(out var cell)
                ? cell
                : null;
            set
            {
                if (symbol.Link is TemplateLink template) template.Cell = value?.Weak;
                else symbol.Link = value?.Weak;
            }
        }

        /// <summary>
        /// For a name that was written in a quasiquote template, the scope its meaning comes from. It is looked up
        /// there, not where the code ends up, so it cannot be captured by a binding there.
        /// </summary>
        internal Environment? Home => (symbol.Link as TemplateLink)?.Home;

        /// <summary>This name as written in a template whose names are looked up in the given scope.</summary>
        internal Symbol WithHome(Environment home)
        {
            var copy = symbol with { };
            copy.Link = new TemplateLink(home);
            copy.FormId = symbol.FormId;
            return copy;
        }
    }
}
