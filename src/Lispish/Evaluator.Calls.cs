using System.Runtime.CompilerServices;

namespace Lispish;

// What more there is to say when there is nothing that can be called.
public sealed partial class Evaluator
{
    private EvalException NotAFunction(List call, SExprBase value) =>
        MutableLookup(call, value) ?? new($"Not a function: {call.First.ToSyntax()}", call.First.Position)
        {
            Explain = where => AdviseNotAFunction(new Diagnostic("Not a function")
            {
                Primary = new Label(default, $"this is {Blame.Describe(value)}"),
                Text = "Only a function can be called, and the first item of a list is what is called.",
                ActualIntro = "But this has the value:",
                Actual = Blame.Shown(value)
            }, call, where)
        };

    // A mutable collection can be changed under a caller, so it is read with a function rather than called.
    private EvalException? MutableLookup(List call, SExprBase value)
    {
        if (value is not DotNetObject
            || Invoke(CoreValue("%mutable-kind"), [value], default) is not StringValue { Value: var kind })
            return null;

        var (read, argument) = kind == "set" ? ("has?", "item") : ("get", "key");
        var name = call.First.ToSyntax();
        var written = call.Count > 1 ? call[1].ToSyntax() : $"<{argument}>";
        return new EvalException($"Not a function: {name} is a mutable {kind}", call.First.Position)
        {
            Explain = _ => new Diagnostic("Not a function")
            {
                Primary = new Label(default, $"this is a mutable {kind}"),
                Text = "A keyword and an immutable map, set or vector can be called, but a mutable one cannot.",
                Hint = $"To look {(kind == "set" ? "an item" : "an entry")} up, use ({read} {name} {written})."
            }
        };
    }

    // A literal at the front of a list is more likely to have been meant as data.
    private static Diagnostic AdviseNotAFunction(Diagnostic diagnostic, List call, SourcePosition at)
    {
        if (CondOfPairs(diagnostic, at) is { } cond) return cond;

        return call.First switch
        {
            // The name of a built-in form that this scope gives to something else.
            Symbol { Package: null } name when CoreForms.Find(name) is { Form.Reserved: false } && !IsOriginal(name.Name) =>
                diagnostic with
                {
                    Hint = $"{name.Name} is a name of your own here, so this does not use the built-in {name.Name}. "
                        + $"To use the built-in one, write {OriginalPrefix}{name.Name}."
                },
            Symbol or List => diagnostic,
            var value when call.Count == 1 && IsValue(value) => AdviseValueAlone(diagnostic, value.ToSyntax(), at),
            _ => diagnostic with
            {
                Hint = $"To write a list of values, use {CallSignature.Of("list", call.Select(i => i.ToSyntax()))} or '{call.ToSyntax()}."
            }
        };
    }

    // The position is that of the value, so the call it is alone in is found first, and then what that is written in.
    private static Diagnostic AdviseValueAlone(Diagnostic diagnostic, string value, SourcePosition at)
    {
        var hint = $"Parentheses always mean a call, so ({value}) calls {value}. To give the value itself, write it "
            + $"without them: {value}. To make a list of it, use (list {value}) or '({value}).";
        diagnostic = diagnostic with { Hint = hint };
        if (EnclosingForms(at) is not [_, var outer, ..]) return diagnostic;

        return Corrected(diagnostic, at.Moved(outer.Position.Line, outer.Position.Column), outer,
            new List([.. outer.Select(Unwrapped)]), Confidence.Likely, $"Write {value} without parentheses",
            $"{hint}\n\nDid you mean:");
    }

    // (cond ((> x 1) :a) (else :b)), with each test and its result in a list, as Scheme and Common Lisp write them.
    private static Diagnostic? CondOfPairs(Diagnostic diagnostic, SourcePosition at)
    {
        if (EnclosingForms(at) is not [var clause, var form, ..]
            || form.First is not Symbol { Package: null, Name: "cond" } || form.Count < 2
            || !form.Rest.All(item => item is List { Count: 2 })
            || form.Rest.First is not List first || first.First is not List || first.Position != clause.Position)
            return null;

        var flat = new System.Collections.Generic.List<SExprBase> { form.First };
        foreach (var item in form.Rest)
        {
            var pair = (List)item;
            flat.Add(pair.First is Symbol { Package: null, Name: "else" or "t" } ? BooleanValue.True : pair.First);
            flat.Add(pair.Rest.First);
        }

        return Corrected(diagnostic, at.Moved(form.Position.Line, form.Position.Column), form, new List([.. flat]),
            Confidence.Likely, "Take the parentheses from around each test and result",
            "cond takes a test and then its result, without parentheses around each pair. Did you mean:");
    }

    // The divisor is the first zero after what is divided, or the only argument. It is underlined if it was written.
    private static EvalException DividedByZero(
        DivideByZeroException cause, IReadOnlyList<SExprBase> args, List? call, SourcePosition at,
        string? hint = null)
    {
        var divisor = args.Count == 1 ? 0 : 1;
        while (divisor < args.Count && !IsZero(args[divisor])) divisor++;
        var written = call is not null && divisor + 1 < call.Count ? call[divisor + 1].Position : default;
        // .NET's own message can be about what .NET was doing, such as "Ratio denominator is zero", so the exception that a
        // catch is given says what the program did.
        return new EvalException("Division by zero", at, new DivideByZeroException("Division by zero", cause))
        {
            Details = written.IsKnown && divisor < args.Count
                ? new Diagnostic("Division by zero") { Primary = new Label(written, "this is zero"), Hint = hint }
                : null
        };
    }

    private static bool IsZero(SExprBase value) => value
        is IntValue { Value: 0 } or ByteValue { Value: 0 } or DecimalValue { Value: 0 }
        || value is BigIntValue big && big.Value.IsZero;

    internal static EvalException NoMethod(
        GenericFunction function, SExprBase[] args, string message, SourcePosition at) =>
        new(message + ForAnEarlierType(function, args), at)
        {
            Explain = _ =>
            {
                var given = $"({string.Join(' ', args.Select(Blame.TypeName))})";
                var methods = function.Specialisers
                    .Select(s => $"({string.Join(' ', s.Select(t => t?.Name ?? "any"))})").ToList();
                return new Diagnostic("No method")
                {
                    Primary = new Label(default, $"{function.Name} has no method for {given}"),
                    ExpectedIntro = "It has methods for:",
                    Expected = methods.Count == 0 ? null : string.Join('\n', methods),
                    Text = ForAnEarlierType(function, args) is { Length: > 0 } earlier ? earlier.TrimStart('.', ' ') : null,
                    Hint = function.ProtocolName is { } protocol ? $"Use extend to give the type the protocol {protocol}."
                        : methods.Count == 0 ? "It has no methods yet. Add one with defmethod."
                        : null
                };
            }
        };

    // Says why a method that seems to fit does not, when it is for another record with the name of the argument's.
    private static string ForAnEarlierType(GenericFunction function, SExprBase[] args)
    {
        var looksRight = function.Specialisers.Any(s =>
            s.Count() == args.Length && s.Zip(args).All(p => p.First is null || p.First.Name == Blame.TypeName(p.Second))
            && s.Zip(args).Any(p => p.First is RecordType type && p.Second is RecordValue record && record.Type != type));
        return looksRight
            ? ". A method for these names is for another definition of the record, as when defrecord has defined it again. " +
              "Define the method again, and make new values"
            : "";
    }

    // The stack check covers a host thread too small for the depth limit to be reached, as a browser's is.
    private void EnterCall(SourcePosition at)
    {
        if (_depth >= MaxCallDepth) throw new EvalException($"Call depth exceeded {MaxCallDepth}", at);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw Runaway() ?? StackFull(at);
        _depth++;
    }

    private static EvalException StackFull(SourcePosition at)
    {
        var said = $"The stack is full after {_depth} nested calls. Recursion that is not a tail call nests; "
                   + "a tail call can go on for ever";
        return new(said, at)
        {
            Explain = _ => new Diagnostic("Too many nested calls")
            {
                Primary = new Label(default, "there is no stack left for this"),
                Text = said,
                Hint = "Make the recursive call the last thing the function does, passing on what it has worked out."
            }
        };
    }

    private static EvalException EndlessExpansion(string macro, SourcePosition at) =>
        new($"Macro expansion of {macro} does not end", at)
        {
            Explain = _ => new Diagnostic("Macro expansion does not end")
            {
                Primary = new Label(default, $"expanding {macro} gives more to expand"),
                Hint = $"Give {macro} a case in which what it makes does not use {macro} again."
            }
        };

    // Returns the endless-expansion error if the stack filled during expansions that do not end, else null. The stack
    // checks of a run call it, because which of them fails first varies.
    private static EvalException? Runaway(in (string Name, SourcePosition At, bool BuiltIn)? expanded = null)
    {
        if (_nestedExpansions > RunawayExpansions && (expanded?.Name ?? _lastMacro) is { } macro)
            return EndlessExpansion(macro, expanded?.At ?? _lastMacroAt);
        if (_depth >= RecursionDepth || _expanding is not { } kept) return null;

        for (var i = Math.Min(_nestedExpansions, kept.Length) - 1; i > 0; i--)
            if (kept[i].Name is { } name && Array.IndexOf(kept, kept[i], 0, i) >= 0)
                return EndlessExpansion(name, kept[i].At);
        return null;
    }

    private static void Keep(string? macro, SourcePosition at)
    {
        if (_nestedExpansions is > 0 and <= ExpansionsKept)
            (_expanding ??= new (string?, SourcePosition)[ExpansionsKept])[_nestedExpansions - 1] = (macro, at);
    }

    // For code outside any function, where it is the source or what a macro made that nests.
    // By reference, to keep Eval's frame small: it is what nests.
    private static void CheckNesting(in (string Name, SourcePosition At, bool BuiltIn)? expanded, SourcePosition at)
    {
        if (RuntimeHelpers.TryEnsureSufficientExecutionStack()) return;
        if (Runaway(expanded) is { } endless) throw endless;
        throw TooDeep(at);
    }

    private static EvalException TooDeep(SourcePosition at) =>
        new("The code is nested too deeply", at)
        {
            Explain = _ => new Diagnostic("The code is nested too deeply")
            {
                Primary = new Label(default, "there is no stack left for this"),
                Hint = "Give the inner parts names with let or define, so that less is nested in one expression."
            }
        };

    // A macro of the core library or of a built-in module is written by the program as any form is, so an error at its
    // call does not say that it was in an expansion.
    private static bool IsBuiltInMacro(MacroValue macro) =>
        !macro.DefinedAt.IsKnown || macro.Environment.ModuleName?.StartsWith("lispish.", StringComparison.Ordinal) == true;

    // Places an error that a call raised. One that blames an argument goes where that argument was written, if the call
    // is there to say, and it was written rather than made by a macro; otherwise it goes on the call.
    internal static EvalException PlaceIn(EvalException error, List? call, SourcePosition at) =>
        // One about a call of a built-in module's function stays as it is until the call that was written is reached.
        error.Fault is not null ? at.IsKnown ? error.Located(call, at) : error
        : PlaceOn(error, error.Blame is { } blame && call is not null && blame.Argument + 1 < call.Count
            ? call[blame.Argument + 1]
            : null, at,
            error.Blame?.Other is { } side && call is not null && side.Argument + 1 < call.Count ? call[side.Argument + 1] : null);

    internal static EvalException PlaceOn(
        EvalException error, SExprBase? written, SourcePosition at, SExprBase? other = null)
    {
        if (error.Blame is not { } blame) return error.At(at);

        var mapped = written is { Position.IsKnown: true } && written.Position != at;
        var beside = other is { Position.IsKnown: true } && other.Position != at ? other.Position : default;
        // With nowhere to put it, it is left to explain itself, which says in words what would be under the call.
        if (!mapped && !at.IsKnown) return error;
        var shown = blame.Explain(mapped, beside);
        // A function given where a value is wanted may have been written to be a vector, as #(1 2) is in Common Lisp.
        if (shown.Hint is null && blame.Actual is ClosureValue function && SourceReading.SpellingAt(function.DefinedAt) == "#(")
            shown = shown with { Hint = "#(...) is a function. A vector is written in square brackets, as in [1 2 3]." };
        var within = mapped && blame.Within is { } find ? find(written!) : default;
        return error.Placed(within.IsKnown ? within : mapped ? written!.Position : at, shown);
    }

    private static SExprBase CallBuiltin(
        BuiltinFunction builtin, SExprBase[] args, SourcePosition at, List? call = null)
    {
        builtin.Deprecated.Value?.Invoke(at);
        if (builtin.Held.Value is { } held) return held.Evaluator.CallHeld(held, args, at, call);
        try
        {
            return builtin.Start is { } start ? start(args, at, call) : builtin.Body(args, at);
        }
        catch (EvalException e) when (e.IsMisuse && at.IsKnown)
        {
            // apply and map give no call to read the arguments from, so only what the built-in takes is said.
            throw e.Placed(at, ExplainShape(call, at, builtin));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw PlaceIn(e, call, at); // builtins don't know where they were called from
        }
        catch (DivideByZeroException e)
        {
            throw DividedByZero(e, args, call, at);
        }
        catch (OverflowException e)
        {
            throw new EvalException("Numeric overflow", at, e);
        }
        catch (Exception e) when (IsUnexpected(e))
        {
            throw Unexpected(e, builtin.Name, at);
        }
    }

    private static SExprBase CallBinary(
        Func<SExprBase, SExprBase, SExprBase> binary, SExprBase left, SExprBase right, List call)
    {
        var at = call.Position;
        try
        {
            return binary(left, right);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw PlaceIn(e, call, at);
        }
        catch (DivideByZeroException e)
        {
            throw DividedByZero(e, [left, right], call, at);
        }
        catch (OverflowException e)
        {
            throw new EvalException("Numeric overflow", at, e);
        }
        catch (Exception e) when (IsUnexpected(e))
        {
            throw Unexpected(e, ((Symbol)call.First).Name, at);
        }
    }
}
