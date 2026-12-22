using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // (defrecord name (field...)) binds a constructor (name), a predicate (name?) and an accessor for each field
    // (name-field) in the current scope.
    private Symbol EvalDefrecord(List form, Environment env)
    {
        if (form.Count != 3 || form[2] is not List fieldList)
            throw BadForm("defrecord expects (defrecord name (field...))", form, env);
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
        _recordTypes[name.Name] = type;
        DefineRecordFunctions(type, env, form.Position);
        return name;
    }

    // The record types by name, whichever scope defined them, for (record-fields "name"), which match reads at expansion.
    private readonly ConcurrentDictionary<string, RecordType> _recordTypes = new();

    // (record-fields "name") is the names of the fields of the record that defrecord last made with that name, or nil.
    private void DefineRecordFields() => DefineBuiltin("record-fields", args => args switch
    {
        [StringValue name] => _recordTypes.TryGetValue(name.Value, out var type)
            ? type.Fields.Reverse().Aggregate(List.Empty, (list, field) => List.Cons(new StringValue(field), list))
            : NilValue.Instance,
        _ => throw new EvalException("record-fields expects (record-fields \"name\")", default)
    },
            signature: "\"name\"", doc: "The names of the fields of the record that defrecord last made with that name, as strings, or nil.");

    // (forget-record "name") stops record-fields from answering for the name, as when a union of records is defined
    // again as a union of types, and a case's name is to be read as a type.
    private void DefineForgetRecord() => DefineBuiltin("forget-record", args => args switch
    {
        [StringValue name] => Boolean(_recordTypes.TryRemove(name.Value, out _)),
        _ => throw new EvalException("forget-record expects (forget-record \"name\")", default)
    },
            signature: "\"name\"", doc: "Stops record-fields from answering for the name, and says whether it did.");

    private static void DefineRecordFunctions(RecordType type, Environment env, SourcePosition definedAt)
    {
        env.Define(type.Name, new BuiltinFunction(type.Name, (args, at) => args.Count == type.Fields.Length
            ? new RecordValue(type, [..args]) { Position = at }
            : throw WrongArity(type, args.Count, definedAt))
            { Signature = string.Join(' ', type.Fields), Doc = $"Makes a {type.Name} record from its fields." });
        DefineRecordPredicateAndAccessors(type, env);
    }

    private static void DefineRecordPredicateAndAccessors(RecordType type, Environment env)
    {
        void Define(string name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> body, string doc) =>
            env.Define(name, new BuiltinFunction(name, body) { Signature = "x", Doc = doc });

        var predicate = type.Name + "?";
        Define(predicate, (args, _) => args.Count == 1
            ? Boolean(args[0] is RecordValue record && record.Type == type)
            : throw new EvalException($"{predicate} takes exactly one argument", default),
            $"True if x is a {type.Name}.");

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
            }, $"The {type.Fields[index]} of a {type.Name}.");
        }
    }
}
