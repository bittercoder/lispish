# Reading a form by its parts

A form's descriptor gives its parts (`FormPart`), and `PartMatcher` says which part each written item is. Macro
expansion (`ExpandParts`) and the search for an `await` (`PartsAwait`) read a form through `PartWalk`, which adds the
groups and clauses, and the names that are bound only after the item that follows them. It allocates nothing.
`Eval` and the forms themselves run from lists.

Stage E1 set out to analyze each form once into a node tree. A tree kept for each list was tried and dropped: nothing
ran faster for it, and building it cost allocation. Running sync and async from a tree that can be executed is left to
the speed stage, with its measurements in `benchmarks/Lispish.Benchmarks/evaluator-baseline.md`.

## Reporting before running

`lispish check` and the editor get their findings from the same method, `Server.Examine`. A form's shape check is the
`Check` of its descriptor, which the evaluator runs before the form, so running and checking word a mistake the same
way. `CheckAsRunTests` holds every form to that, and holds wrong argument counts to it too. `CheckStatically` is for
what a form only finds wrong as it goes, and returns something from: reading a definition, or `let`'s bindings.

`SymbolResolver.Calls` lists the calls in a file, with whether each one can wait and whether its head is a local.
`Server.BadForms` reads that list and has no walk of its own. `Server.Unjudged` says which stretches no pass reports on.

What is still written more than once:

- `PartWalk` cannot say what is wrong with a form, so `NativeShape` matches native forms and macro shapes separately.
- The scoping rules are in `ExpandParts`, `PartsAwait`, `SymbolResolver` and `CompletionScope`, and they differ.
  Expansion collects every name, to hide macros. The `await` search collects the names of forms, and those that `define`
  gives in a body. The resolver builds scopes, and binds a late name even if no item follows it. Completion reads the
  text up to the cursor.
- `SymbolResolver` has its own list of the forms whose bodies can and cannot wait, beside what the evaluator refuses.
  Some are macros of the core library, such as `go`, which have no descriptor to say it.
- `Server.Analysis` names the forms whose insides are not calls (`NotCalls`) and finds data frame verbs by name.
