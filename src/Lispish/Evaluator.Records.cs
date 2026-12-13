using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // (defrecord name (field...)) binds a constructor (name), a predicate (name?) and an accessor for each field
    // (name-field) in the current scope.
    private Symbol EvalDefrecord(List form, Environment env)
    {
        if (form.Count != 3 || form[2] is not List fieldList)
            throw new EvalException("defrecord expects (defrecord name (field...))", form.Position);
        if (form[1] is not Symbol { Package: null } name)
            throw new EvalException(
                $"defrecord: expected a symbol to name the record, got {form[1].ToSyntax()}", form[1].Position);
        if (BuiltinType.TryFind(name.Name, out _))
            throw new EvalException($"defrecord: {name.Name} is the name of a built-in type", name.Position);

        RequireBindable(name);

        var fields = ImmutableArray.CreateBuilder<string>(fieldList.Count);
        foreach (var field in fieldList)
        {
            if (field is not Symbol { Package: null } symbol)
                throw new EvalException(
                    $"defrecord: field names must be symbols, got {field.ToSyntax()}", field.Position);
            if (fields.Contains(symbol.Name))
                throw new EvalException($"defrecord: duplicate field: {symbol.Name}", symbol.Position);
            fields.Add(symbol.Name);
        }

        var type = new RecordType(name.Name, fields.MoveToImmutable(), this);
        env.DefineType(type);
        DefineRecordFunctions(type, env);
        return name;
    }

    private static void DefineRecordFunctions(RecordType type, Environment env)
    {
        env.Define(type.Name, new BuiltinFunction(type.Name, (args, at) => args.Count == type.Fields.Length
            ? new RecordValue(type, [..args]) { Position = at }
            : throw new EvalException(
                $"{type.Name} takes {type.Fields.Length} argument(s) but was given {args.Count}", default)));
        DefineRecordPredicateAndAccessors(type, env);
    }

    private static void DefineRecordPredicateAndAccessors(RecordType type, Environment env)
    {
        void Define(string name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> body) =>
            env.Define(name, new BuiltinFunction(name, body));

        var predicate = type.Name + "?";
        Define(predicate, (args, _) => args.Count == 1
            ? Boolean(args[0] is RecordValue record && record.Type == type)
            : throw new EvalException($"{predicate} takes exactly one argument", default));

        for (var i = 0; i < type.Fields.Length; i++)
        {
            var index = i;
            var accessor = $"{type.Name}-{type.Fields[i]}";
            Define(accessor, (args, _) =>
            {
                if (args.Count != 1) throw new EvalException($"{accessor} takes exactly one argument", default);
                return args[0] is RecordValue record && record.Type == type
                    ? record.Values[index]
                    : throw EvalException.Blaming($"{accessor}: expected a {type.Name}, got {args[0].ToSyntax()}",
                        new Blame(0, accessor, type.Name, args[0]));
            });
        }
    }
}
