using System.Collections.Concurrent;
using System.Reflection.Emit;

namespace Lispish;

// The classes that reify forms make objects of: one is made for a form once, and shared where forms are alike.
public sealed partial class Evaluator
{
    // A class made for a form, and what each object of it needs: the functions, and how each method calls its own.
    internal sealed record Reified(Type Type, IReadOnlyList<SExprBase> Functions,
        IReadOnlyList<ParameterSpec?[]> Taken,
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

    internal SExprBase EvalReify(List form, Environment env) => Instantiate(form, env, ReifiedClass(form, env), null);

    // What is written for the base class's constructor, in (:extends Type (:args argument...)).
    internal static IEnumerable<SExprBase> ReifyArguments(List form) => form.Rest.OfType<List>()
        .Where(c => c is { Count: >= 2, First: KeywordValue { Name: "extends" } })
        .SelectMany(c => c.Rest.Rest.OfType<List>())
        .Where(c => c is { IsEmpty: false, First: KeywordValue { Name: "args" } })
        .SelectMany(c => c.Rest);

    // The class that the form makes an object of.
    internal Reified ReifiedClass(List form, Environment env)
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
    internal SExprBase Instantiate(List form, Environment env, Reified made, IReadOnlyList<SExprBase>? given)
    {
        var functions = EvalMethods(made.Functions, made.Taken, env, new ClassScope { Type = made.Type });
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
            if (!reader.Meta.IsEmpty)
                throw MetaProblem("reify: an object takes no Lispish metadata", form.Position, "Wrong place for metadata",
                    "this object has no name to keep it under", "Write the class with defclass, or leave the key out.");
            // What attributes were given can't be compared, so a class that has any belongs to its form alone.
            var key = HasAttributes(spec) ? null : ((string, string)?)(form.ToSyntax(), types + Signature(spec));
            if (key is { } known && _reifiedByText.TryGetValue(known, out var shared))
            {
                made = shared with { Functions = reader.Functions, Taken = reader.Taken };
                return;
            }

            FieldBodies? bodies = null;
            var (typeName, type) = DotNet.DefineClass(LoadContext(), "reify", null, "Reified", _ => spec,
                builder => bodies = new FieldBodies(builder));
            Made(typeName);
            made = new Reified(type, reader.Functions, reader.Taken, bodies!.Entries);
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
}
