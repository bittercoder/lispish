namespace Lispish;

// (definterface Name member...) makes a public .NET interface that Name stands for in the current scope. A generic one
// is written Name<T,U>, and Name then stands for it as List does for List<>.
public sealed partial class Evaluator
{
    // The name of the interface as written, where one is.
    internal static Symbol DefinterfaceName(List form) =>
        form.Count >= 2 && form[1] is Symbol { Package: null } written
            ? written
            : throw Misshapen("definterface expects (definterface Name member...)", form);

    internal Symbol EvalDefinterface(List form, Environment env)
    {
        var written = DefinterfaceName(form);

        var (bare, typeParameters) = TypeNames.TrySplitGeneric(written.Name, out _, out var arguments)
            ? (written.Name[..written.Name.IndexOf('<')], arguments)
            : (written.Name, []);
        var name = new Symbol(bare) { Position = written.Position };
        RequireBindable(name, env);
        foreach (var part in bare.Split('.').Concat(typeParameters))
            RequireIdentifier(part, written, "definterface");

        var (context, members) = TakeLoadContext(form.Rest.Rest, "definterface");
        var reader = new TypeReader(this, env, "definterface");
        Define(form, "definterface", () =>
        {
            var key = DotNet.DefineInterface(LoadContext(context), env.ModuleName, bare, typeParameters,
                (builder, parameters) =>
                {
                    for (var i = 0; i < parameters.Length; i++) reader.Names[typeParameters[i]] = parameters[i];
                    reader.Names[written.Name] = parameters.Length == 0 ? builder : builder.MakeGenericType(parameters);
                    return reader.ReadInterface(members);
                },
                () => new NamedBodies(this, reader.Functions.Select(f => Eval(f, env)).ToArray()));
            env.DefineAlias(bare, Made(key));
        });
        return name;
    }
}
