using System.Runtime.Loader;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

// (defclass Name option... member...) makes a public .NET class that Name stands for in the current scope. The forms
// are described in site/classes.md. An attribute is named by its type, with or without "Attribute" on the end, in a
// namespace that is imported or System. Methods run their bodies as functions, and can be called by anything that can
// call .NET, such as a framework that finds endpoints or handlers by their attributes.
public sealed partial class Evaluator
{
    internal static Symbol DefclassName(List form) =>
        form.Count >= 2 && form[1] is Symbol { Package: null } name
            ? name
            : throw Misshapen("defclass expects (defclass Name option... member...)", form,
                form.Count >= 2 ? form[1] : null, form.Count >= 2 ? "this is not a name" : null);

    internal Symbol EvalDefclass(List form, Environment env)
    {
        var name = DefclassName(form);
        RequireBindable(name, env);
        foreach (var part in name.Name.Split('.')) RequireIdentifier(part, name, "defclass");

        var reader = new TypeReader(this, env, "defclass");
        var (context, members) = TakeLoadContext(form.Rest.Rest, "defclass");
        var closed = members.Any(m => m is List { IsEmpty: false, First: KeywordValue { Name: "closed" } });
        if (closed && !DotNet.HasClosedTypes)
            throw new EvalException("defclass: closed classes need .NET 11 or later", form.Position);
        Define(form, "defclass", () =>
        {
            var scope = new ClassScope();
            var (key, type) = DotNet.DefineClass(LoadContext(context), "defclass", env.ModuleName, name.Name,
                builder =>
                {
                    reader.Names[name.Name] = builder;
                    return reader.ReadClass(members);
                },
                _ => new NamedBodies(this, EvalMethods(reader.Functions, reader.Taken, env, scope)), closed);
            scope.Type = type;
            Replace($"{env.ModuleName}.{name.Name}", scope.Type.Assembly);
            env.DefineAlias(name.Name, Made(key));
            Annotate(env, name.Name, reader.Meta, form.Position);
        });
        return name;
    }

    // The assembly of each class as last defined here, and those that a later definition has replaced.
    private readonly Dictionary<string, Assembly> _latestClasses = new(StringComparer.Ordinal);
    private readonly HashSet<Assembly> _replacedClasses = [];

    private void Replace(string name, Assembly assembly)
    {
        lock (_replacedClasses)
        {
            if (_latestClasses.TryGetValue(name, out var old)) _replacedClasses.Add(old);
            _latestClasses[name] = assembly;
        }
    }

    /// <summary>The assemblies of <see cref="DefinedAssemblies"/>, without the classes redefined here since.</summary>
    public override IEnumerable<Assembly> CurrentAssemblies()
    {
        // Not those of other evaluators' own contexts, which go when they do.
        lock (_replacedClasses)
            return [.. DefinedAssemblies().Where(a => !_replacedClasses.Contains(a)
                && (!a.IsCollectible || AssemblyLoadContext.GetLoadContext(a) == _collectible))];
    }

    // The functions of a class's methods, which is where base and raise-event can be used.
    private SExprBase[] EvalMethods(IReadOnlyList<SExprBase> functions, IReadOnlyList<ParameterSpec?[]> taken,
        Environment env, ClassScope scope)
    {
        var inside = new Environment(env) { Class = scope };
        return functions.Select((f, i) => Holding(Eval(f, inside), taken[i], inside)).ToArray();
    }

    // A member's arguments are converted by .NET, so its written types are only what set! holds its parameters to.
    private SExprBase Holding(SExprBase function, ParameterSpec?[] taken, Environment env) =>
        function is ClosureValue closure && taken.Any(p => p?.Written is not null)
            ? closure with
            {
                Assigned = ClosureValue.Remembered(closure.Parameters.Length, at =>
                    at < taken.Length && taken[at] is { Written: { } written, Type: var type, Name: var name }
                    && ReadAssigned(name, written, env) is { } declared
                        // .NET takes nil for a reference.
                        ? (type is { IsValueType: false } ? Nullable(declared) : declared, env)
                        : null)
            }
            : function;

    // Reports what goes wrong in making a type at the form that asked for it.
    private static void Define(List form, string what, Action make)
    {
        try
        {
            make();
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
        catch (Exception e) when (e is TypeLoadException or ArgumentException or InvalidOperationException
                                      or NotSupportedException)
        {
            throw new EvalException($"{what}: {e.Message}", form.Position);
        }
    }

    // The methods of a named class find their functions by number, as they are the same for every object.
    private sealed class NamedBodies(Evaluator evaluator, SExprBase[] functions) : IMethodBodies
    {
        public void Load(ILGenerator il, int function, Func<MethodEntry, MethodEntry> shape)
        {
            var id = DefinedMethods.Register(shape(new MethodEntry(evaluator, functions[function])));
            evaluator.Owns(id);
            il.Emit(OpCodes.Ldc_I4, id);
            il.Emit(OpCodes.Call, typeof(DefinedMethods).GetMethod(nameof(DefinedMethods.Entry))!);
        }
    }

    // (:meta (Attribute arg... :Name value...) (key argument...) ...): the .NET attributes are given back, and the
    // Lispish keys are added to the set.
    private IReadOnlyList<CustomAttributeBuilder> ReadAttributes(SExprBase option, Environment env, string target, MetaSet set)
    {
        if (!MetaClause.Is(option))
            throw MetaProblem($"defclass: expected (:meta ...), got {option.ToSyntax()}", option.Position,
                "Bad metadata", "this is not a (:meta ...) clause",
                "After the type write the entries in (:meta ...), as in (x int (:meta (FromHeader))).");

        var made = new System.Collections.Generic.List<CustomAttributeBuilder>();
        foreach (var attribute in ((List)option).Rest)
        {
            var (written, call) = MetaEntry(attribute);
            if (FindMetaKey(written.Name, env) is not null)
            {
                AddMeta(set, attribute, target, env);
                continue;
            }

            var type = FindAttribute(written, env)
                ?? throw (char.IsUpper(written.Name[0])
                    ? MetaProblem($"defclass: unknown attribute {written.Name}", written.Position, "Unknown attribute",
                        $"no attribute is named {written.Name}", "Import its namespace, or write the attribute's full name.")
                    : UnknownMetaKey(written, KeyNames(env)));
            var positional = new System.Collections.Generic.List<SExprBase>();
            var named = new System.Collections.Generic.List<(string, SExprBase)>();
            var items = call.Rest.ToArray();
            for (var i = 0; i < items.Length; i++)
            {
                if (items[i] is KeywordValue keyword)
                {
                    if (i + 1 >= items.Length)
                        throw new EvalException($"defclass: :{keyword.Name} has no value", keyword.Position);
                    named.Add((keyword.Name, Eval(items[++i], env)));
                }
                else if (named.Count > 0)
                    throw new EvalException(
                        "defclass: an attribute's arguments come before its named values", items[i].Position);
                else positional.Add(Eval(items[i], env));
            }

            made.Add(DotNet.MakeAttribute(type, positional, named, call.Position));
        }

        return made;
    }

    private static Type? FindAttribute(Symbol written, Environment env)
    {
        var spaces = new[] { "" }.Concat(ImportsFor(written, env).Spaces.Select(s => s + ".")).Append("System.");
        foreach (var space in spaces)
        foreach (var name in new[] { written.Name, written.Name + "Attribute" })
            if (DotNet.TryFindType(ExpandTypeName(space + name, written, env), out var type)
                && typeof(Attribute).IsAssignableFrom(type))
                return type;
        return null;
    }
}
