using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // (defrecord name (field...)) binds a constructor (name), a predicate (name?) and an accessor for each field
    // (name-field) in the current scope.
    // What defrecord refuses of how it is written: its name and the list of its fields.
    internal static (Symbol Name, ImmutableArray<string> Fields) ReadDefrecord(List form, Environment env)
    {
        if (form.Count != 3 || form[2] is not List fieldList)
            throw BadForm("defrecord expects (defrecord name (field...))", form, env,
                form.Count == 3 ? form[2] : null, form.Count == 3 ? "this is not a list of fields" : null);
        if (form[1] is not Symbol { Package: null } name)
            throw Misshapen($"defrecord: expected a symbol to name the record, got {form[1].ToSyntax()}", form,
                form[1], "this is not a name");
        if (BuiltinType.TryFind(name.Name, out _))
            throw new EvalException($"defrecord: {name.Name} is the name of a built-in type", name.Position);

        RequireBindable(name, env);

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

        return (name, fields.MoveToImmutable());
    }

    internal Symbol EvalDefrecord(List form, Environment env)
    {
        var (name, fields) = ReadDefrecord(form, env);
        var type = new RecordType(name.Name, fields, this);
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
        _ => throw EvalException.Misused("record-fields expects (record-fields \"name\")")
    },
            signature: "\"name\"", doc: "The names of the fields of the record that defrecord last made with that name, as strings, or nil.");

    // (record-of x) is the record that a name stands for where the macro being expanded was called, as a list of a number
    // for its type, its name and its fields, or nil. The name is found by its test, name?, which is what the code that match
    // makes calls, so a record is seen as that code will see it. x can also be such a test itself.
    private void DefineRecordOf() => DefineBuiltin("record-of", args => args switch
    {
        [BuiltinFunction test] => DescribeRecord(test.Tests),
        [Symbol name] => DescribeRecord(FindRecord(name)),
        _ => throw EvalException.Misused("record-of expects a name or a record's test")
    },
            signature: "name", doc: "A list of a number that tells a record type apart, its name and its fields, for the record that name? tests for where the macro being expanded was called, or nil. It also takes the test itself.");

    private RecordType? FindRecord(Symbol name)
    {
        var (first, then) = ScopesOf(name, _expandingIn ?? _global);
        var test = name.Name + "?";
        return (first.TryLookup(test, out var value) || then?.TryLookup(test, out value) == true)
               && value is BuiltinFunction { Tests: var tested }
            ? tested
            : null;
    }

    private static SExprBase DescribeRecord(RecordType? type) => type is null
        ? NilValue.Instance
        : List.Cons(Numbers.Int(type.Id), List.Cons(new StringValue(type.Name),
            type.Fields.Reverse().Aggregate(List.Empty, (list, field) => List.Cons(new StringValue(field), list))));

    // (calling-module) is the name of the module that the macro being expanded was called in, or "" outside any.
    private void DefineCallingModule() => DefineBuiltin("calling-module", args => args.Count == 0
        ? new StringValue(_expandingIn?.ModuleName ?? "")
        : throw EvalException.Misused("calling-module takes no arguments"),
            signature: "", doc: "The name of the module where the macro being expanded was called, or \"\" outside a module.");

    // (forget-record "name") stops record-fields from answering for the name, as when a union of records is defined
    // again as a union of types, and a case's name is to be read as a type.
    private void DefineForgetRecord() => DefineBuiltin("forget-record", args => args switch
    {
        [StringValue name] => Boolean(_recordTypes.TryRemove(name.Value, out _)),
        _ => throw EvalException.Misused("forget-record expects (forget-record \"name\")")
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
        void Define(string name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> body, string doc,
            RecordType? tests = null) =>
            env.Define(name, new BuiltinFunction(name, body) { Signature = "x", Doc = doc, Tests = tests });

        var predicate = type.Name + "?";
        Define(predicate, (args, _) => args.Count == 1
            ? Boolean(args[0] is RecordValue record && record.Type == type)
            : throw EvalException.Misused($"{predicate} takes exactly one argument"),
            $"True if x is a {type.Name}.", type);

        for (var i = 0; i < type.Fields.Length; i++)
        {
            var index = i;
            var accessor = $"{type.Name}-{type.Fields[i]}";
            Define(accessor, (args, _) =>
            {
                if (args.Count != 1) throw EvalException.Misused($"{accessor} takes exactly one argument");
                return args[0] is RecordValue record && record.Type == type
                    ? record.Values[index]
                    : throw EvalException.Blaming($"{accessor}: expected a {type.Name}, got {args[0].ToSyntax()}",
                        new Blame(0, accessor, type.Name, args[0]));
            }, $"The {type.Fields[index]} of a {type.Name}.");
        }
    }
}
