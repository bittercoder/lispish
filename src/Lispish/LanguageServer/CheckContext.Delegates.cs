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

            if (MemberTarget(head, call) is not var (type, member, instance, taken, item)) return [];
            var found = new System.Collections.Generic.List<DelegateArgument>();
            foreach (var at in functions.Where(i => i >= taken))
                if (DotNet.DelegateTaken(type, member, instance, call.Count - 1 - taken, at - taken, Arity(call[at + 1]),
                        Imports, item) is var (name, function))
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

        private Type? DotNetNamed(SExprBase written) =>
            written is Symbol name && Named(file, lists, quiet: true)(name) is NamedType { Name: var typeName }
            && (BuiltInType.Converted(typeName) ?? (BuiltInType.All.ContainsKey(typeName) ? null : DotNet.FindTypeOrNull(typeName)))
                is { } type
                ? type
                : null;

        // The type whose member a call is of, how many of its parts say which, and the type of the items of a receiver that
        // is a collection of Lispish's.
        private (Type Type, string Member, bool Instance, int Taken, TypeExpr? Item)? MemberTarget(Symbol head, List call)
        {
            if (head.Package is { } package)
                return DotNetNamed(new Symbol(package) { Position = head.Position }) is { } owner
                    ? (owner, head.Name, false, 0, null)
                    : null;
            if (head.Name == "new" && _typeSource.IsLanguage(head))
                return call.Count > 1 && DotNetNamed(call[1]) is { } made ? (made, "new", false, 1, null) : null;

            TypeExpr? receiver;
            string member;
            int taken;
            if (DotNet.IsMemberName(head.Name))
            {
                if (call.Count < 2) return null;
                if (call[1] is List { Count: > 1, First: Symbol { Name: "new" } } constructed)
                    return DotNetNamed(constructed[1]) is { } built ? (built, head.Name[1..], true, 1, null) : null;
                (receiver, member, taken) = (Inference.TypeOf(call[1])?.Type, head.Name[1..], 1);
            }
            else if (Evaluator.MayBeChain(head) && !file.Named(head.Name).Any()
                     && Evaluator.DotParts(head.Name.TrimStart('?')) is { Count: > 1 } parts
                     && !_reassigned.Contains(parts[0].Text)
                     && !(head.Position.IsKnown && resolver.Resolve(_index.Offset(head.Position)) is { Declaration: not null }))
            {
                var owner = new Symbol(string.Join('.', parts.Take(parts.Count - 1).Select(p => p.Text))) { Position = head.Position };
                (receiver, member, taken) = (parts.Count == 2 ? KnownAs(owner)?.Type : WalkChain(owner, 0), parts[^1].Text, 0);
            }
            else return null;

            if (receiver is null) return null;
            switch (TypeSubstitution.WithoutNil(receiver))
            {
                case NamedType { Name: "List" or "Vector" or "Set" or "Seq" or "LazySeq" or "Array", Arguments: [var item] }:
                    return (typeof(IEnumerable<DotNet.Item>), member, true, taken, item);
                case NamedType { Arguments.Count: 0, Name: var typeName }
                    when DotNetNamed(new Symbol(typeName) { Position = head.Position }) is { } type:
                    return (type, member, true, taken, null);
                default:
                    return null;
            }
        }
    }
}
