using System.Collections.Immutable;
using System.Text;

namespace Lispish;

public static partial class Parser
{
    /// <summary>
    /// Splits the template of <c>$</c> into the control string for <c>String.Format</c> and the expressions that were
    /// in its braces. A bare token ends at its first <c>:</c> or <c>,</c>, which starts a format or a width as in C#,
    /// so <c>Type:Member</c> has to be inside parentheses there. Anything else is read as it would be in code.
    /// </summary>
    internal static (string Control, List<SExprBase> Expressions) ParseInterpolation(
        string template, SourcePosition at = default)
    {
        var reader = at.KeepsOldForms ? Readers.CommonLisp : Readers.Lispish;
        var control = new StringBuilder();
        var expressions = new List<SExprBase>();
        var i = 0;
        while (i < template.Length)
        {
            var c = template[i];
            if (c is '{' or '}' && i + 1 < template.Length && template[i + 1] == c)
            {
                control.Append(c).Append(c);
                i += 2;
                continue;
            }
            if (c == '}') throw Unmatched();
            if (c != '{')
            {
                control.Append(c);
                i++;
                continue;
            }

            var opened = i;
            i = SkipSpace(i + 1);
            if (i == template.Length) throw Unmatched();
            expressions.Add(Placed(ReadExpression(ref i), at));
            var suffix = SkipSpace(i);
            if (suffix == template.Length) throw Unmatched();
            var close = suffix;
            if (template[suffix] is ',' or ':')
            {
                close = template.IndexOfAny(['{', '}'], suffix);
                if (close < 0 || template[close] != '}') throw Unmatched();
            }
            else if (template[suffix] != '}')
            {
                throw new FormatException(
                    $"expected }}, a width or a format after {template[(opened + 1)..i].Trim()} in {Quoted()}");
            }

            control.Append('{').Append(expressions.Count - 1).Append(template, suffix, close - suffix + 1);
            i = close + 1;
        }
        return (control.ToString(), expressions);

        string Quoted() => new StringValue(template).ToSyntax();

        FormatException Unmatched() => new($"unmatched brace in {Quoted()}");

        int SkipSpace(int from)
        {
            while (from < template.Length && char.IsWhiteSpace(template[from])) from++;
            return from;
        }

        SExprBase ReadExpression(ref int at)
        {
            try
            {
                // The reader takes } and : to be parts of names, so names and characters are cut out of the template here.
                if (template[at] is '\'' or '`' or '@')
                {
                    var head = new Symbol(template[at] switch { '`' => "quasiquote", '@' => "deref", _ => "quote" });
                    at = SkipSpace(at + 1);
                    if (at == template.Length) throw Unmatched();
                    return List.Cons(head, List.Cons(ReadExpression(ref at), List.Empty), default);
                }
                if (template[at] is '(' or '[' or '"' || template.AsSpan(at).StartsWith("#("))
                    return ReadAt(template, ref at, reader);

                // The character after \ or #\ is taken whatever it is, and a letter may start a name such as space.
                var prefix = Scanning.CharacterPrefix(template.AsSpan(at));
                var end = prefix > 0 ? Math.Min(at + prefix + 1, template.Length) : at;
                if (prefix == 0 || (end > at + prefix && char.IsLetter(template[end - 1])))
                    while (end < template.Length && !EndsToken(end, end == at)) end++;
                if (end == at) throw new FormatException($"expected an expression in {Quoted()}");
                var token = template[at..end];
                at = end;
                return reader.ReadOne(token);
            }
            catch (ParseException e)
            {
                // The line and column would be ones within the expression, so they are left off.
                throw new FormatException($"in {Quoted()}: {e.Detail}", e);
            }
        }

        // A keyword starts with a colon, and the comma in List<int,string> is part of the name.
        bool EndsToken(int at, bool first) => template[at] switch
        {
            ':' => !first,
            ',' => !TypeNames.IsGenericComma(template, at),
            var other => char.IsWhiteSpace(other) || other is '{' or '}' or '(' or ')' or '"' or ';'
        };
    }

    /// <summary>The template of a call of <c>$</c>, which is the last thing given to it, or null for other code.</summary>
    internal static StringValue? TemplateOfString(SExprBase code) =>
        code is List { Count: >= 2, First: Symbol { Package: null } head } call && Evaluator.Unprefixed(head.Name) == "$"
            ? call.Last() as StringValue
            : null;

    /// <summary>What a template has in its braces, or nothing if running the $ would refuse it.</summary>
    internal static List<SExprBase> ExpressionsIn(StringValue template)
    {
        try
        {
            return ParseInterpolation(template.Value).Expressions;
        }
        catch (FormatException)
        {
            return [];
        }
    }

    // Reads the one expression that starts at the given index, and leaves the index after it.
    private static SExprBase ReadAt(string text, ref int at, ILispReader written)
    {
        var stack = RentStack();
        try
        {
            var reader = new Cursor(text[at..], stack, (SExpressionReader)written, TextPoint.Start);
            var result = reader.ReadExpr();
            at += reader.Offset;
            return result;
        }
        finally
        {
            ReturnStack(stack);
        }
    }

    // Positions within a template would point at the wrong lines, so all of an expression is placed at the string that
    // holds it, which also says whether its old forms are kept.
    private static SExprBase Placed(SExprBase expression, SourcePosition at) => expression switch
    {
        List { IsEmpty: false } list => List.Cons(Placed(list.First, at), (List)Placed(list.Rest, at), at),
        VectorValue vector => new VectorValue([.. vector.Items.Select(item => Placed(item, at))]) { Position = at },
        MapValue map => new MapValue(map.Items.ToImmutableDictionary(
            entry => Placed(entry.Key, at), entry => Placed(entry.Value, at))) { Position = at },
        SetValue set => new SetValue([.. set.Items.Select(item => Placed(item, at))]) { Position = at },
        _ => expression with { Position = at }
    };
}
