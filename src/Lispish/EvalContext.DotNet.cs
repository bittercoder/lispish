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
internal static partial class CoreEvalContext
{
    extension(EvalContext context)
    {
        /// <summary>An argument of a .NET member, where a cast also says which type the member is given.</summary>
        internal SExprBase EvalArgument(SExprBase argument) => context.Evaluator.EvalArgument(argument, context.WrittenIn);

        // A type's name with the aliases in it expanded, as it means where it is written.
        internal string ExpandAliases(Symbol name) => Evaluator.ExpandTypeName(name, context.WrittenIn);

        /// <summary>Lets a name be written for a type, in this scope.</summary>
        internal void DefineAlias(string alias, string type) => context.WrittenIn.DefineAlias(alias, type);

        /// <summary>The type that a name has been given in this scope, or null.</summary>
        internal string? OwnAlias(string alias) => !context.WrittenIn.IsGuarded && context.WrittenIn.TryGetOwnAlias(alias, out var type) ? type : null;

        /// <summary>Lets the extension methods of a namespace be called, in this scope.</summary>
        internal void ImportNamespace(string space) => context.WrittenIn.Import(space);

        // The type that a name stands for, as ExpandAliases reads it. "forPattern" words the error for a
        // name that is not a type as a pattern's, where the name is in one.
        internal Type FindType(Symbol name, bool forPattern = false)
        {
            try
            {
                return DotNet.FindType(context.ExpandAliases(name), name.Position);
            }
            catch (EvalException e) when (forPattern)
            {
                e = context.Evaluator.InPattern(e, name, name.Home ?? context.WrittenIn);
                throw e;
            }
        }

        /// <summary>What an event's place names; null if it is not a place a member is in.</summary>
        internal MemberPlace? ReadMemberPlace(SExprBase written, SourcePosition at) =>
            context.Evaluator.ReadMemberPlace(written, at, context.WrittenIn);

        /// <summary>
        /// Whether what is written could be read as a member: Type:Member, (.Member object) or a name with a dot in it.
        /// Nothing is evaluated, so whether there is such a member is not asked.
        /// </summary>
        internal bool MayBeMemberPlace(SExprBase written) => Evaluator.WithColon(written, context.WrittenIn) switch
        {
            Symbol name => name.Package is not null || Evaluator.MayBeChain(name),
            List { IsEmpty: false, First: Symbol { Package: null } head } => DotNet.IsMemberName(head.Name),
            _ => false
        };

        /// <summary>
        /// The error for a form that is not written as it should be, which also offers the form without the words for its
        /// parts that were written in it.
        /// </summary>
        internal EvalException BadForm(string message, List form, SExprBase? wrong = null, string? label = null) =>
            Evaluator.BadForm(message, form, context.WrittenIn, wrong, label);

        /// <summary>The options of a query, such as <c>:recursive</c> and <c>:match "x"</c>, their values evaluated.</summary>
        internal Evaluator.QueryOptions ReadOptions(List options, string form, params string[] flags) =>
            context.Evaluator.ReadOptions(options, context.WrittenIn, form, flags);

        internal IEnumerable<(string Name, string? Space, string Kind)> TypesInScope() =>
            context.Evaluator.TypesInScope(context.WrittenIn);

        internal IEnumerable<(string Name, string? Space, string Kind)>? TypesExported(string module) =>
            context.Evaluator.TypesExported(module);

        internal Type ImplementedType(SExprBase written) => context.Evaluator.ImplementedType(written, context.WrittenIn);

        internal bool TypePasses(string name, string kind, Type? implementing, string? field, Environment? module) =>
            context.Evaluator.TypePasses(name, kind, module ?? context.WrittenIn, implementing, field);

        internal Environment? ModuleScope(string name) => context.Evaluator.ModuleScope(name);

        internal string AskedField(SExprBase written) => context.Evaluator.AskedField(written, context.WrittenIn);

        internal (SExprBase Written, Environment Scope) TypeWritten(SExprBase written) =>
            context.Evaluator.TypeWritten(written, context.WrittenIn);

        internal IReadOnlyList<TypeValue>? ValuesOf(SExprBase type, Environment scope) => context.Evaluator.ValuesOf(type, scope);

        /// <summary>A record type that the language has, to make records of.</summary>
        internal RecordType LanguageType(string name) => context.Evaluator.LanguageType(name);
    }
}
