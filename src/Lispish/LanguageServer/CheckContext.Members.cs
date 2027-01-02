using System.Collections.Concurrent;
using System.Reflection;

namespace Lispish.LanguageServer;

// Which member of which .NET type a call is of.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        private Environment? _imported;

        // What the file's top-level imports name a .NET type as.
        private Environment Aliases
        {
            get
            {
                if (_imported is not null) return _imported;
                _imported = new Environment();
                foreach (var form in lists.Forms.OfType<List>())
                    foreach (var (written, type) in TypeAliases.In(form))
                        TypeAliases.Define(_imported, written.Name, type);
                return _imported;
            }
        }

        // Taken is how many parts after the head say which member it is. Item is the type of the items of a receiver that
        // is a collection of Lispish's, which .NET has no type for.
        private sealed record DotNetMember(
            Type Type, string Name, bool Instance, int Taken, TypeExpr? Receiver = null, TypeExpr? Item = null);

        private DotNetMember? MemberOf(Symbol head, List call)
        {
            if (head.Package is { } package)
                return DotNetNamed(new Symbol(package) { Position = head.Position }) is { } owner
                    ? new(owner, head.Name, Instance: false, Taken: 0)
                    : null;
            if (head.Name == "new" && _typeSource.IsLanguage(head))
                return call.Count > 1 && DotNetNamed(call[1]) is { } made ? new(made, "new", Instance: false, Taken: 1) : null;

            TypeExpr? receiver;
            string member;
            int taken;
            if (DotNet.IsMemberName(head.Name))
            {
                if (call.Count < 2) return null;
                // The class that the receiver is made of on the spot.
                if (call[1] is List { Count: > 1, First: Symbol { Name: "new" } } constructed)
                    return DotNetNamed(constructed[1]) is { } built
                        ? new(built, head.Name[1..], Instance: true, Taken: 1, Inference.TypeOf(call[1])?.Type)
                        : null;
                (receiver, member, taken) = (Inference.TypeOf(call[1])?.Type, head.Name[1..], 1);
            }
            else if (Evaluator.MayBeChain(head) && !file.Named(head.Name).Any()
                     && Evaluator.DotParts(head.Name.TrimStart('?')) is { Count: > 1 } parts
                     && !IsAssigned(new Symbol(parts[0].Text) { Position = head.Position })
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
                    return new(typeof(IEnumerable<DotNet.Item>), member, Instance: true, taken, receiver, item);
                case NamedType { Name: DictionaryTypes.Name }:
                    return new(typeof(Dictionary<object, object>), member, Instance: true, taken, receiver);
                case NamedType { Arguments.Count: 0, Name: var typeName }
                    when DotNetNamed(new Symbol(typeName) { Position = head.Position }) is { } type:
                    return new(type, member, Instance: true, taken, receiver);
                default:
                    return null;
            }
        }

        // What a written name means as a type. As to the run, an alias of the file's comes first, then a type of the
        // program's, then the language's. Expanded is set where it is an alias of the file's.
        private TypeExpr Meant(Symbol written, out string? expanded)
        {
            expanded = Evaluator.ExpandAliases(written.Name, Aliases);
            if (expanded != written.Name) return TypeExpr.Any;
            expanded = null;
            return Named(file, lists, quiet: true)(written);
        }

        private Type? DotNetNamed(SExprBase written)
        {
            if (written is not Symbol name) return null;
            var read = Meant(name, out var alias);
            return alias is not null ? MadeBy(Evaluator.ExpandGlobalAliases(alias))
                : read is NamedType { Name: var typeName } ? MadeBy(typeName)
                : null;
        }

        // What a call of a .NET member takes, where that is declared, with the call cut down to its arguments.
        private (CallSignature, List)? DotNetSignature(List call)
        {
            if (call.First is not Symbol head || IsAssigned(head)
                || MemberOf(head, call) is not { } of || call.Count <= of.Taken)
                return null;
            var name = of.Name == "new" && !of.Instance ? $"new {DotNet.NameOf(of.Type)}" : head.ToSyntax();
            var given = call.Count - 1 - of.Taken;
            SExprBase[] arguments = [.. call.Skip(1 + of.Taken)];
            var signature = EntrySignature(of, arguments, name)
                ?? ItemSignature(of, arguments, name)
                ?? (of.Item is null ? DotNet.DeclaredSignature(of.Type, of.Name, of.Instance, given, name) : null);
            return signature is null ? null : (signature, BindingList.Build([head, .. arguments], call.Position));
        }

        // The members of a typed dictionary that are given a key or a value.
        private CallSignature? EntrySignature(DotNetMember of, SExprBase[] given, string name)
        {
            if (!of.Instance || of.Receiver is not { } receiver || DictionaryTypes.Of(receiver) is not var (key, value))
                return null;
            // TryRemove also takes a pair, and then its one argument is not a key.
            if (of.Name == "TryRemove" && given is [var only])
                return Inference.TypeOf(only)?.Type.ToString().Contains("KeyValuePair") == true
                    ? null
                    : new CallSignature(name, [(Parameter)"key" with { Type = key }]);
            var arguments = DictionaryTypes.Arguments(DictionaryMethods(of, given.Length), given.Length);
            if (arguments.All(a => a is null)) return null;
            return new CallSignature(name, arguments.Select((argument, i) => argument is var (parameter, isKey, _)
                && !DictionaryTypes.Widens(receiver, isKey ? key : value, given[i], KnownAs(given[i])?.Type)
                ? (Parameter)parameter with
                {
                    // A default may be nil, which is then what is given back.
                    Type = isKey ? key
                        : of.Name == "GetValueOrDefault" && MayHoldNil(of.Type) ? TypeSubstitution.Union(value, TypeExpr.Nil)
                        : value
                }
                : $"arg{i}"));
        }

        // The members of a typed .NET list that are given an item or its index.
        private CallSignature? ItemSignature(DotNetMember of, SExprBase[] given, string name)
        {
            if (!of.Instance || of.Receiver is not { } receiver || DictionaryTypes.ItemOfList(receiver) is not { } item
                || given is not [.., var last])
                return null;
            var index = (Parameter)"index" with { Type = new NamedType("Integer") };
            var taken = DictionaryTypes.Widens(receiver, item, last, KnownAs(last)?.Type)
                ? "item"
                : (Parameter)"item" with { Type = item };
            return (of.Name, given.Length) switch
            {
                ("Add" or "Contains" or "IndexOf" or "Remove", 1) => new CallSignature(name, [taken]),
                ("Item", 1) => new CallSignature(name, [index]),
                ("Item" or "Insert", 2) => new CallSignature(name, [index, taken]),
                _ => null
            };
        }

        // Whether .NET's type of a dictionary's values takes a nil, which an int does not.
        private static bool MayHoldNil(Type dictionary) =>
            dictionary.GetGenericArguments() is not [_, var held] || DotNet.TryConvert(NilValue.Instance, held, out _);

        private static IEnumerable<MethodBase> DictionaryMethods(DotNetMember of, int given)
        {
            var type = of.Type.IsGenericType && of.Type.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>)
                ? typeof(ConcurrentDictionary<,>)
                : typeof(Dictionary<,>);
            var member = of.Name != "Item" ? of.Name : given == 1 ? "get_Item" : "set_Item";
            if (member == "GetValueOrDefault")
                return typeof(System.Collections.Generic.CollectionExtensions).GetMethods().Where(m => m.Name == member);
            return type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == member && m.IsSpecialName == (of.Name == "Item"));
        }
    }
}
