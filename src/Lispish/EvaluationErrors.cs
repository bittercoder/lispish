namespace Lispish;

// EvalException members that only the evaluator uses: placing, copying and re-raising errors.
internal static class EvaluationErrors
{
    extension(EvalException)
    {
        /// <summary>What is wrong with what a command was asked to do, which no source shows.</summary>
        internal static EvalException CommandLine(
            string message, string title, string hint, string? said = null, Exception? cause = null) =>
            new(message, default, cause) { Explain = _ => new Diagnostic(title) { Text = said ?? message, Hint = hint } };

        /// <summary>A built-in given too few arguments or too many, for whatever called it to explain from its signature.</summary>
        internal static EvalException Misused(string message) => new(message, default) { IsMisuse = true };

        /// <summary>An error about one of a built-in's arguments, for whatever called it to place.</summary>
        internal static EvalException Blaming(string message, Blame blame, Exception? cause = null) =>
            new(message, default, cause) { Blame = blame };

        /// <summary>
        /// An error about a call of a function of a built-in module. The caret goes under what the program wrote for the
        /// part at fault, or under the whole call.
        /// </summary>
        internal static EvalException About(string message, CallFault fault, Exception? cause = null) =>
            new(message, default, cause) { Fault = fault };
    }

    extension(EvalException error)
    {
        /// <summary>The same error, shown at the call of the macro that raised it.</summary>
        internal EvalException RefusedBy(string macro, SourcePosition call) => new(error.Detail, call, error.InnerException)
        {
            InExpansion = true, Trace = error.Trace, OldFormRefusal = error.OldFormRefusal, IsOldForm = error.IsOldForm, IsImpossibleType = error.IsImpossibleType,
            Explain = _ =>
            {
                var shown = error.Diagnostic;
                return shown with
                {
                    Primary = new Label(call, shown.Primary?.Text ?? $"the macro {macro} refused this"), Fixes = []
                };
            }
        };

        internal bool IsWithin(Environment env)
        {
            for (var scope = env; error.Within is not null && scope is not null; scope = scope.Parent)
                if (scope == error.Within) return true;
            return false;
        }

        // Called from an exception filter as the error leaves a function, so nothing is done until there is an error. It
        // returns false, to catch nothing.
        internal bool LeavingCall(string? function, SourcePosition at)
        {
            // A call inside the core library, or one that a macro of its wrote of a function for its own use.
            if (!at.IsKnown || function?.StartsWith('%') == true) return false;
            (error.Trace ??= new CallTrace()).Add(function is null || Evaluator.IsGensym(function) ? "a function" : function, at);
            error.Explained = null;
            return false;
        }

        /// <summary>
        /// The same error, to be raised anew. The calls gathered from here on are its own: an error that has been caught
        /// can be thrown or awaited again, maybe by several threads, and the first one's calls have nothing to do with it.
        /// </summary>
        internal EvalException Again(SourcePosition at, bool keepCalls = false)
        {
            var again = error.At(error.Position.IsKnown ? error.Position : at);
            again.Trace = keepCalls ? error.Trace?.Copy() : null;
            again.Rethrown = error;
            return again;
        }

        // Called from an exception filter as an error leaves a catch clause. One that throws what was caught straight
        // back carries on where it was, so it keeps the calls made up to there. It returns false, to catch nothing.
        internal bool LeavingCatch(Exception caught)
        {
            if (error.Rethrown is null || error.Rethrown != caught) return false;
            error.Trace = error.Rethrown.Trace?.Copy();
            error.Explained = null;
            return false;
        }

        /// <summary>The same error about the argument that a fault is now at.</summary>
        internal EvalException Refault(CallFault fault, int argument) =>
            new(error.Detail, default, error.InnerException)
            {
                Fault = fault with { At = Spot.Arg(argument) },
                Trace = error.Trace
            };

        /// <summary>The same error, about another of the arguments.</summary>
        internal EvalException Reblame(int argument, int? other = null) =>
            new(error.Detail, default, error.InnerException)
            {
                Blame = error.Blame! with
                {
                    Argument = argument,
                    Other = error.Blame.Other is { } side && other is { } moved
                        ? (moved, side.Value, side.Title)
                        : error.Blame.Other
                },
                Trace = error.Trace
            };

        /// <summary>
        /// The same error, once it is out of the code that ships with Lispish: under the part of the call it is about
        /// where the program's call is to be had, and otherwise under the whole call.
        /// </summary>
        internal EvalException Located(Environment env, SourcePosition call)
        {
            if (error.Fault is null) return error.At(call);

            List? written = null;
            for (var scope = env; scope is not null && written is null; scope = scope.Parent) written = scope.Call;
            return error.Located(written, call);
        }

        /// <summary>The same, given what was written for the call.</summary>
        internal EvalException Located(List? written, SourcePosition call)
        {
            if (error.Fault is not CallFault fault) return error.At(call);

            var at = fault.At.Find(written)?.Position ?? call;
            return new EvalException(error.Detail, at, error.InnerException)
            {
                // The message says which form this is, so it does not say which macro made it as well.
                InExpansion = true, Details = fault.Explain(error.Detail, written), CallAt = call, Trace = error.Trace
            };
        }

        /// <summary>The same error, saying which macro made the code that failed.</summary>
        internal EvalException InExpansionOf(string macro)
        {
            var suffix = $" (in expansion of {macro})";

            // Nothing at the call is at fault as written, so it says where to look.
            Diagnostic Said(Diagnostic made) => made with
            {
                Title = made.Title + suffix,
                Primary = made.Primary is { Text: null } primary
                    ? primary with { Text = $"in the code that {macro} makes of this" }
                    : made.Primary,
                Hint = made.Hint ?? $"(macroexpand-1 '({macro} ...)) shows the code that was made."
            };

            return new(error.Detail + suffix, error.Position, error.InnerException)
            {
                InExpansion = true,
                OldFormRefusal = error.OldFormRefusal,
                IsOldForm = error.IsOldForm, IsImpossibleType = error.IsImpossibleType,
                Blame = error.Blame,
                Fault = error.Fault,
                CallAt = error.CallAt,
                Within = error.Within,
                Trace = error.Trace,
                Explain = _ => Said(error.Diagnostic)
            };
        }

        /// <summary>The same error, at a position. What caused it, if .NET threw something, is kept.</summary>
        internal EvalException At(SourcePosition at) => error.Fault is not null && at.IsKnown
            ? error.Located((List?)null, at)
            : new(error.Detail, at, error.InnerException)
            {
                Fault = error.Fault,
                InExpansion = error.InExpansion, Details = error.Details, Explain = error.Explain, Blame = error.Blame,
                CallAt = error.CallAt,
                Deliberate = error.Deliberate,
                Within = error.Within, Trace = error.Trace
            };

        /// <summary>The same error, saying as well which line of a file it happened on.</summary>
        internal EvalException OnLine(string where) =>
            new($"{error.Detail} ({where})", error.Position, error.InnerException)
            {
                InExpansion = error.InExpansion, CallAt = error.CallAt, Trace = error.Trace,
                Explain = _ =>
                {
                    var shown = error.Diagnostic;
                    return shown with { Text = $"{(shown.Text is { } text ? text + "\n\n" : "")}It failed on {where}." };
                }
            };

        /// <summary>The same error, placed at a position, to say more when it is shown.</summary>
        internal EvalException Explaining(SourcePosition at, Func<SourcePosition, Diagnostic> explain) =>
            new(error.Detail, at, error.InnerException) { Explain = explain, Trace = error.Trace };

        /// <summary>The same error, placed at a position and saying more.</summary>
        internal EvalException Placed(SourcePosition at, Diagnostic details) =>
            new(error.Detail, at, error.InnerException) { Details = details, Trace = error.Trace };
    }
}
