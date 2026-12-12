using System.Collections.Concurrent;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Lispish;

// (reify clause...) makes one object of a class without a name, whose methods see the variables around it.
// Also (base .Method object argument...) and (raise-event object Name argument...), for use in the class's own methods.
public sealed partial class Evaluator
{
    // A class made for a form, and what each object of it needs: the functions, and how each method calls its own.
    private sealed record Reified(Type Type, IReadOnlyList<SExprBase> Functions,
        IReadOnlyList<(int Function, Func<MethodEntry, MethodEntry> Shape)> Entries);

    // By the form, so that evaluating it again doesn't make another class, and also by how it is written, as a macro
    // makes a new form each time it is expanded.
    private readonly ConditionalWeakTable<List, ConcurrentDictionary<string, Reified>> _reified = new();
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

    private SExprBase EvalReify(List form, Environment env)
    {
        var reader = new TypeReader(this, env, "reify");
        var clauses = form.Rest.OfType<List>()
            .Where(c => c is { Count: >= 2, First: KeywordValue { Name: "extends" or "implements" } })
            .ToList();
        var types = string.Join(";", clauses.Select(c => reader.ClauseType(c).AssemblyQualifiedName));

        var byForm = _reified.GetValue(form, _ => new());
        if (!byForm.TryGetValue(types, out var made))
        {
            made = _reifiedByText.GetOrAdd((form.ToSyntax(), types), _ => Make(form, reader));
            byForm[types] = made;
        }

        var functions = EvalMethods(made.Functions, env, new ClassScope { Type = made.Type });
        object[] entries = made.Entries
            .Select(e => (object)e.Shape(new MethodEntry(this, functions[e.Function])))
            .ToArray();
        var arguments = clauses
            .Where(c => c.First is KeywordValue { Name: "extends" })
            .SelectMany(c => c.Rest.Rest.OfType<List>())
            .Where(c => c is { IsEmpty: false, First: KeywordValue { Name: "args" } })
            .SelectMany(c => c.Rest)
            .Select(a => EvalArgument(a, env))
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

    private Reified Make(List form, TypeReader reader)
    {
        FieldBodies? bodies = null;
        Reified? made = null;
        Define(form, "reify", () =>
        {
            var (_, type) = DotNet.DefineClass("reify", null, "Reified", _ => reader.ReadClass(form.Rest),
                builder => bodies = new FieldBodies(builder));
            made = new Reified(type, reader.Functions, bodies!.Entries);
        });
        return made!;
    }

    private static Type EnclosingClass(List form, Environment env, string what) =>
        env.Class?.Type ?? throw new EvalException($"{what} can only be used in the methods of a class", form.Position);

    private SExprBase EvalBase(List form, Environment env)
    {
        if (form.Count < 3 || form[1] is not Symbol { Package: null } method || !DotNet.IsMemberName(method.Name))
            throw new EvalException("base expects (base .Method object argument...)", form.Position);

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
            throw new EvalException("raise-event expects (raise-event object Name argument...)", form.Position);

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
