namespace Lispish.LanguageServer;

// The functions that a call gives to .NET as delegates.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        private IReadOnlyList<DelegateArgument> Delegates(List call)
        {
            if (call.First is not Symbol head || _reassigned.Contains(head.Name)) return [];
            // Asked of every call, so what cannot be of .NET is turned away before its arguments are looked at.
            var converts = head is { Package: null, Name: "cast" or "as" } && _typeSource.IsLanguage(head);
            if (!converts && head.Package is null && head.Name != "new" && !DotNet.IsMemberName(head.Name)
                && !Evaluator.MayBeChain(head))
                return [];
            var functions = Enumerable.Range(0, call.Count - 1).Where(i => IsFunction(call[i + 1])).ToList();
            if (functions.Count == 0) return [];

            if (converts)
                return call.Count == 3 && functions.Contains(1) && DotNetNamed(call[1]) is { } cast
                    && DotNet.DelegateShape(cast) is { } shape
                        ? [new(1, "value", shape)]
                        : [];

            if (MemberOf(head, call) is not { } of) return [];
            var found = new System.Collections.Generic.List<DelegateArgument>();
            foreach (var at in functions.Where(i => i >= of.Taken))
                if (DotNet.DelegateTaken(of.Type, of.Name, of.Instance, call.Count - 1 - of.Taken, at - of.Taken,
                        Arity(call[at + 1]), Imports, of.Item) is var (name, function))
                    found.Add(new(at, name, function));
            return found;
        }

        private bool IsFunction(SExprBase code) =>
            code is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } }
            || code is Symbol symbol && _typeSource.CalleeOf(symbol) is { };

        // How many arguments a function takes, where that is told by how it is written.
        private (int Least, int Most)? Arity(SExprBase code)
        {
            if (code is Symbol symbol && _typeSource.CalleeOf(symbol) is Callable.Program { Closure: var closure })
                return (closure.Required, closure.TakesMore ? int.MaxValue : closure.Required + closure.OptionalCount);
            if (code is not List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
                || BindingList.Items(lambda[1]) is not { } parameters)
                return null;
            var required = parameters.TakeWhile(p => !Evaluator.IsMarker(p)).Count();
            return (required, parameters.Any(Evaluator.IsRestMarker) ? int.MaxValue : Evaluator.ByPlace(parameters).Count());
        }
    }
}
