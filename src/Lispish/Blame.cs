using System.Text;

namespace Lispish;

// Formats a Blame. The record itself is in Lispish.Abstractions.
internal static class Blamed
{
    private const int MaxValue = 400; // characters of a value that are shown
    private const int MaxItems = 100;
    private const int MaxNesting = 10;

    extension(Blame)
    {
        /// <summary>
        /// A value as it is shown in an error, cut short if it is very long. A lazy sequence is not read to show it, as
        /// that could go on for ever, or do something: what it has not produced yet is shown as "...".
        /// </summary>
        internal static string Shown(SExprBase value) => Blame.ShownWithin(value, MaxValue);

        internal static string ShownWithin(SExprBase value, int longest)
        {
            var text = new StringBuilder();
            Write(text, value, 0);
            if (text.Length <= longest) return text.ToString();
            return text.ToString(0, char.IsHighSurrogate(text[longest - 1]) ? longest - 1 : longest) + "…";
        }

        /// <summary>The Lispish name for the type of a value.</summary>
        internal static string TypeName(SExprBase value) => value.KindName;

        /// <summary>The Lispish name for a .NET type, where it has one.</summary>
        internal static string TypeName(Type type) => Type.GetTypeCode(type) switch
        {
            _ when type.IsEnum => DotNet.NameOf(type),
            TypeCode.String => KindNames.String,
            TypeCode.Char => KindNames.Character,
            TypeCode.Boolean => KindNames.Boolean,
            TypeCode.Int32 or TypeCode.Int64 => KindNames.Integer,
            TypeCode.Single => KindNames.Single,
            TypeCode.Double => KindNames.Double,
            TypeCode.Decimal => KindNames.Decimal,
            _ => DotNet.NameOf(type)
        };

        internal static string Describe(SExprBase value)
        {
            var name = TypeName(value);
            return value is NilValue ? name
                : name == "LazySeq" ? "a lazy sequence"
                : name == "Seq" ? "a sequence"
                : $"{("AEIOU".Contains(name[0]) ? "an" : "a")} {name}";
        }
    }

    extension(Blame blame)
    {
        /// <summary>The diagnostic. It is mapped if the argument's own expression can be underlined.</summary>
        public Diagnostic Explain(bool mapped, SourcePosition other = default)
        {
            if (blame.Other is var (argument, value2, heading))
            {
                var (first, second) = argument < blame.Argument ? (value2, blame.Actual) : (blame.Actual, value2);
                return new Diagnostic(heading)
                {
                    Primary = mapped ? new Label(default, $"this is {Blame.Describe(blame.Actual)}") : null,
                    Secondary = mapped && other.IsKnown ? [new Label(other, $"this is {Blame.Describe(value2)}")] : [],
                    Text = $"{blame.Function} compares two values of one kind, and was given {Blame.Shown(first)}, {Blame.Describe(first)}, "
                        + $"and {Blame.Shown(second)}, {Blame.Describe(second)}.",
                    Hint = blame.Hint
                };
            }

            if (blame.Fault is var (title, note))
                return new Diagnostic(title)
                {
                    Primary = mapped ? new Label(default, note)
                        : blame.LabelsCall ? new Label(default, $"{blame.Function} is given {Blame.Shown(blame.Actual)}: {note}") : null,
                    ExpectedIntro = blame.Wanted?.Intro ?? "Expected:",
                    Expected = blame.Wanted?.Expected,
                    ActualIntro = "But it was given:",
                    Actual = blame.Wanted?.Given,
                    Hint = blame.Hint
                };

            var value = Blame.Shown(blame.Actual);
            return new Diagnostic("Type mismatch")
            {
                Headline = Headlines.Needs(blame.Function, blame.Expected),
                Primary = mapped ? new Label(default, $"this is {Blame.Describe(blame.Actual)}")
                    : blame.LabelsCall ? new Label(default, $"{blame.Function} is given {Blame.Describe(blame.Actual)} in this") : null,
                ExpectedIntro = blame.Every
                    ? $"The {blame.Function} {blame.Sort} expects arguments of this type:"
                    : $"The {blame.Function} {blame.Sort} expects this argument to be of this type:",
                Expected = blame.Expected,
                ActualIntro = mapped ? "But this argument has this value:" : "But it was given this value:",
                Actual = value,
                Hint = blame.Hint
            };
        }
    }

    // Writes as ToSyntax does, stopping once there is more than will be shown.
    private static void Write(StringBuilder text, SExprBase value, int nesting)
    {
        if (text.Length > MaxValue) return;
        switch (value)
        {
            // Shown with what it holds, as println shows it, and not by the long name of its class.
            case DotNetObject { Value: IKeptDictionary } held when held.CollectionText() is { } entries:
                text.Append(entries);
                break;
            case ISequence or RecordValue when nesting >= MaxNesting:
                text.Append("...");
                break;
            case List { Count: 2, First: Symbol { Package: null } head } quoted
                when List.QuotePrefix(head.Name) is { } prefix
                     && !(prefix == "~" && quoted[1] is Symbol { Name: ['@', ..] }):
                text.Append(prefix);
                Write(text, quoted[1], nesting + 1);
                break;
            case List list when ReaderFunction.Written(list) is { } function:
                text.Append(function);
                break;
            case VectorValue or MapValue or SetValue or PairValue when nesting >= MaxNesting:
                text.Append("...");
                break;
            case PairValue pair:
                WriteEach(text, "#<pair ", [pair.First, pair.Second], nesting, '>');
                break;
            case VectorValue vector:
                WriteEach(text, "[", vector.Items, nesting, ']');
                break;
            case SetValue set:
                WriteEach(text, "#{", set.Items, nesting, '}');
                break;
            case MapValue map:
                WriteEach(text, "{", map.Items.SelectMany(e => new[] { e.Key, e.Value }), nesting, '}');
                break;
            case List or ConsSequence or LazySeq or VectorTail:
                WriteItems(text, (ISequence)value, nesting);
                break;
            // Whether a record is a sequence, and what is in it, is found out by running its methods.
            case RecordValue record when record.IsSequence:
                text.Append("#<").Append(record.Type.Name).Append('>');
                break;
            case RecordValue { Type.Printer: null } record:
                text.Append("#<").Append(record.Type.Name);
                for (var i = 0; i < record.Values.Length; i++)
                {
                    text.Append(" :").Append(record.Type.Fields[i]).Append(' ');
                    Write(text, record.Values[i], nesting + 1);
                }

                text.Append('>');
                break;
            default:
                text.Append(value.ToSyntax());
                break;
        }
    }

    private static void WriteEach(StringBuilder text, string open, IEnumerable<SExprBase> items, int nesting, char close)
    {
        text.Append(open);
        var count = 0;
        foreach (var item in items)
        {
            if (text.Length > MaxValue) break;
            if (count > 0) text.Append(' ');
            if (count++ == MaxItems)
            {
                text.Append("...");
                break;
            }

            Write(text, item, nesting + 1);
        }

        text.Append(close);
    }

    private static void WriteItems(StringBuilder text, ISequence sequence, int nesting)
    {
        text.Append('(');
        var count = 0;
        foreach (var item in ProducedItems.Of(sequence))
        {
            if (count > 0) text.Append(' ');
            if (item is null || count++ == MaxItems)
            {
                text.Append("...");
                break;
            }

            Write(text, item, nesting + 1);
            if (text.Length > MaxValue) break;
        }

        text.Append(')');
    }

    // What a .NET object is called when it is what Lispish itself made, or has no name that a program could write.
    internal static string ObjectTypeName(Type type)
    {
        if (typeof(Task).IsAssignableFrom(type)) return "Task";
        type = DotNet.Unmarked(type);
        if (type.IsGenericType && type.GetGenericArguments()[0] == typeof(object))
        {
            if (type.GetGenericTypeDefinition() == typeof(Dictionary<,>)) return "MutableDictionary";
            if (type.GetGenericTypeDefinition() == typeof(HashSet<>)) return "MutableSet";
        }

        return !type.IsVisible && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            ? "Sequence"
            : Blame.TypeName(type);
    }
}
