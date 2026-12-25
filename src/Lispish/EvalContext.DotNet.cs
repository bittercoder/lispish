namespace Lispish;

// What the event of add! or remove! is a member of, once that has been evaluated.
internal abstract record MemberPlace;

// A member of a type, with the aliases in its name expanded.
internal sealed record StaticMember(Symbol Member) : MemberPlace;

// A member of an object, which is the first of the arguments; the rest are an indexer's.
internal sealed record ObjectMember(string Member, SExprBase[] Arguments) : MemberPlace;

// A ?. met a nil, so there is nothing to do.
internal sealed record NilMember : MemberPlace
{
    public static NilMember Instance { get; } = new();
}

// What the .NET forms need besides what every form is given. Each is one thing a form asks of the program around it,
// and is what an extension outside this assembly would have to be offered.
public readonly partial struct EvalContext
{
    /// <summary>An argument of a .NET member, where a cast also says which type the member is given.</summary>
    internal SExprBase EvalArgument(SExprBase argument) => _evaluator.EvalArgument(argument, _scope);

    // A type's name with the aliases in it expanded, as it means where it is written: that of a symbol from a macro's
    // template is the macro's scope.
    internal string ExpandAliases(string written, Symbol? at = null) =>
        Evaluator.ExpandAliases(written, at?.Home ?? _scope);

    // As ExpandAliases, but a name from a template that the macro's scope has no alias for is looked for where the form
    // is run, as the expansion itself may have defined it there, with import or defclass.
    internal string ExpandAliasesOrHere(Symbol name) =>
        Evaluator.ExpandAliases(name.Name, name.Home ?? _scope, otherwise: _scope);

    /// <summary>Lets a name be written for a type, in this scope.</summary>
    internal void DefineAlias(string alias, string type) => _scope.DefineAlias(alias, type);

    /// <summary>Lets the extension methods of a namespace be called, in this scope.</summary>
    internal void ImportNamespace(string space) => _scope.Import(space);

    // The type that a name stands for where it is written, as ExpandAliases reads it. "forPattern" words the error for a
    // name that is not a type as a pattern's, where the name is in one.
    internal Type FindType(Symbol name, bool forPattern = false)
    {
        try
        {
            return DotNet.FindType(ExpandAliases(name.Name, name), name.Position);
        }
        catch (EvalException e) when (forPattern)
        {
            e = _evaluator.InPattern(e, name, name.Home ?? _scope);
            throw e;
        }
    }

    /// <summary>What an event's place names; null if it is not a place a member is in.</summary>
    internal MemberPlace? ReadMemberPlace(SExprBase written, SourcePosition at) =>
        _evaluator.ReadMemberPlace(written, at, _scope);

    /// <summary>
    /// The error for a form that is not written as it should be, which also offers the form without the words for its
    /// parts that were written in it.
    /// </summary>
    internal EvalException BadForm(string message, List form, SExprBase? wrong = null, string? label = null) =>
        Evaluator.BadForm(message, form, _scope, wrong, label);

    /// <summary>The options of a query, such as <c>:recursive</c> and <c>:match "x"</c>, their values evaluated.</summary>
    internal Evaluator.QueryOptions ReadOptions(List options, string form, params string[] flags) =>
        _evaluator.ReadOptions(options, _scope, form, flags);

    /// <summary>A record type that the language has, to make records of.</summary>
    internal RecordType LanguageType(string name) => _evaluator.LanguageType(name);
}
