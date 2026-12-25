using System.Collections.Concurrent;
using System.Reflection.Emit;

namespace Lispish;

// (reify clause...) makes one object of a class without a name, whose methods see the variables around it.
// Also (base .Method object argument...) and (raise-event object Name argument...), for use in the class's own methods.
public sealed partial class Evaluator
{
    // A class made for a form, and what each object of it needs: the functions, and how each method calls its own.
    private sealed record Reified(Type Type, IReadOnlyList<SExprBase> Functions,
        IReadOnlyList<(int Function, Func<MethodEntry, MethodEntry> Shape)> Entries);

    // By the form, so that evaluating it again doesn't make another class. A macro makes a new form each time it is
    // expanded, so a class is also shared by forms that are written alike and mean the same types. Each form keeps its
    // own functions, as symbols that are written alike can stand for different things.
    private readonly ConcurrentDictionary<(string, string), Reified> _reifiedByText = new();

    private sealed class FieldBodies(TypeBuilder builder) : IFieldBodies
    {
        public FieldBuilder Field { get; } = builder.DefineField("__functions", typeof(object[]),
            System.Reflection.FieldAttributes.Private);

        public System.Collections.Generic.List<(int, Func<MethodEntry, MethodEntry>)> Entries { get; } = [];

        public void Load(ILGenerator il, int function, Func<MethodEntry, MethodEntry> shape)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, Field);
            il.Emit(OpCodes.Ldc_I4, Entries.Count);
            il.Emit(OpCodes.Ldelem_Ref);
            Entries.Add((function, shape));
        }
    }

    private SExprBase EvalReify(List form, Environment env) => Instantiate(form, env, ReifiedClass(form, env), null);

    // What is written for the base class's constructor, in (:extends Type (:args argument...)).
    private static IEnumerable<SExprBase> ReifyArguments(List form) => form.Rest.OfType<List>()
        .Where(c => c is { Count: >= 2, First: KeywordValue { Name: "extends" } })
        .SelectMany(c => c.Rest.Rest.OfType<List>())
        .Where(c => c is { IsEmpty: false, First: KeywordValue { Name: "args" } })
        .SelectMany(c => c.Rest);

    // The class that the form makes an object of.
    private Reified ReifiedClass(List form, Environment env)
    {
        var reader = new TypeReader(this, env, "reify");
        var clauses = form.Rest.OfType<List>()
            .Where(c => c is { Count: >= 2, First: KeywordValue { Name: "extends" or "implements" } })
            .ToList();
        var types = string.Join(";", clauses.Select(c => reader.ClauseType(c).AssemblyQualifiedName));

        var byForm = PerEvaluator<List, ConcurrentDictionary<string, Reified>>.GetOrAdd(form, this, static _ => new());
        if (!byForm.TryGetValue(types, out var made))
        {
            made = Make(form, types, reader);
            byForm[types] = made;
        }

        return made;
    }

    // The arguments are those given, if they have been evaluated already, as ones that await are.
    private SExprBase Instantiate(List form, Environment env, Reified made, IReadOnlyList<SExprBase>? given)
    {
        var functions = EvalMethods(made.Functions, env, new ClassScope { Type = made.Type });
        object[] entries = made.Entries
            .Select(e => (object)e.Shape(new MethodEntry(this, functions[e.Function])))
            .ToArray();
        var arguments = (given ?? ReifyArguments(form).Select(a => EvalArgument(a, env)))
            .Prepend(new DotNetObject(entries))
            .ToArray();
        try
        {
            return DotNet.Construct(made.Type, arguments);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
    }

    private Reified Make(List form, string types, TypeReader reader)
    {
        Reified? made = null;
        Define(form, "reify", () =>
        {
            var spec = reader.ReadClass(form.Rest);
            // What attributes were given can't be compared, so a class that has any belongs to its form alone.
            var key = HasAttributes(spec) ? null : ((string, string)?)(form.ToSyntax(), types + Signature(spec));
            if (key is { } known && _reifiedByText.TryGetValue(known, out var shared))
            {
                made = shared with { Functions = reader.Functions };
                return;
            }

            FieldBodies? bodies = null;
            var (typeName, type) = DotNet.DefineClass(LoadContext(), "reify", null, "Reified", _ => spec,
                builder => bodies = new FieldBodies(builder));
            Made(typeName);
            made = new Reified(type, reader.Functions, bodies!.Entries);
            if (key is { } unknown) _reifiedByText.TryAdd(unknown, made);
        });
        return made!;
    }

    private static IEnumerable<MemberSpec> Members(TypeSpec spec) =>
        spec.Methods.Concat(spec.Properties.Concat(spec.Events).SelectMany(p => p.Accessors));

    private static bool HasAttributes(TypeSpec spec) => spec.Attributes.Count > 0
        || spec.Properties.Concat(spec.Events).Any(p => p.Attributes.Count > 0)
        || Members(spec).Any(m => m.Attributes.Count > 0 || m.Parameters.Any(p => p.Attributes.Count > 0));

    // The types that the text of a form turned out to mean.
    private static string Signature(TypeSpec spec) => string.Join(";", Members(spec)
            .Select(m => string.Join(",", m.Parameters.Select(p => p.Type).Append(m.Returns)
                .Select(t => t?.AssemblyQualifiedName ?? t?.ToString()))))
        + string.Join(";", spec.Properties.Concat(spec.Events).Select(p => p.Type?.AssemblyQualifiedName));

    private static Type EnclosingClass(List form, Environment env, string what) =>
        env.Class?.Type ?? throw new EvalException($"{what} can only be used in the methods of a class", form.Position);

    private SExprBase EvalBase(List form, Environment env)
    {
        if (form.Count < 3 || form[1] is not Symbol { Package: null } method || !DotNet.IsMemberName(method.Name))
            throw WithClauseWords(new EvalException("base expects (base .Method object argument...)", form.Position), form, env);

        var type = EnclosingClass(form, env, "base");
        var args = form.Rest.Rest.Select(a => EvalArgument(a, env)).ToArray();
        try
        {
            return DotNet.CallBase(type, method.Name[1..], args);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
    }

    private SExprBase EvalRaiseEvent(List form, Environment env)
    {
        if (form.Count < 3 || form[2] is not Symbol { Package: null } name)
            throw WithClauseWords(
                new EvalException("raise-event expects (raise-event object Name argument...)", form.Position), form, env);

        var type = EnclosingClass(form, env, "raise-event");
        var target = Eval(form[1], env);
        var args = form.Rest.Rest.Rest.Select(a => EvalArgument(a, env)).ToArray();
        try
        {
            return DotNet.RaiseEvent(type, target, name.Name, args);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }
    }
}
