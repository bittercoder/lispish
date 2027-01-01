using System.Runtime.Loader;

namespace Lispish;

public sealed partial class Evaluator
{
    private CollectibleTypes? _collectible;

    // The names under which the types made here can be found, which are forgotten when this is disposed.
    private readonly System.Collections.Generic.List<string> _typeNames = [];

    /// <summary>
    /// Where the .NET types that are made here are loaded, unless the form that makes one says otherwise with
    /// <c>(:assembly-load-context :default)</c> or <c>:collectible</c>.
    /// </summary>
    public AssemblyLoadContextKind DefaultAssemblyLoadContext { get; set; }

    private AssemblyLoadContext LoadContext(AssemblyLoadContextKind? asked = null)
    {
        if ((asked ?? DefaultAssemblyLoadContext) == AssemblyLoadContextKind.Default) return AssemblyLoadContext.Default;
        lock (_typeNames)
        {
            ThrowIfDisposed();
            return _collectible ??= new CollectibleTypes();
        }
    }

    private string Made(string typeName)
    {
        lock (_typeNames) _typeNames.Add(typeName);
        return typeName;
    }

    private void UnloadTypes()
    {
        lock (_typeNames)
        {
            DotNet.ForgetTypes(_typeNames);
            _typeNames.Clear();
            if (_collectible is not null) DotNet.ForgetJsonTypes();
            _collectible?.Unload();
            _collectible = null;
        }
    }

    // Takes (:assembly-load-context kind) out of the members of a form that makes a type.
    private static (AssemblyLoadContextKind?, List) TakeLoadContext(List members, string what)
    {
        AssemblyLoadContextKind? asked = null;
        var others = new System.Collections.Generic.List<SExprBase>();
        foreach (var member in members)
        {
            if (member is not List { IsEmpty: false, First: KeywordValue { Name: "assembly-load-context" } } option)
            {
                others.Add(member);
                continue;
            }

            asked = option is { Count: 2 } && option[1] is KeywordValue { Name: "collectible" or "default" } kind
                ? kind.Name == "default" ? AssemblyLoadContextKind.Default : AssemblyLoadContextKind.Collectible
                : throw new EvalException(
                    $"{what}: expected (:assembly-load-context kind), with a kind of :collectible or :default",
                    option.Position);
        }

        return (asked, new List([.. others]));
    }
}
