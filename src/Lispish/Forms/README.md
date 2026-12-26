# Reading a form by its parts

A form's descriptor gives its parts (`FormPart`), and `PartMatcher` says which part each written item is. Macro
expansion (`ExpandParts`) and the search for an `await` (`PartsAwait`) read a form through `PartWalk`, which adds the
groups and clauses, and the names that are bound only after the item that follows them. It allocates nothing.
`Eval` and the forms themselves run from lists.

Stage E1 set out to analyze each form once into a node tree. A tree kept for each list was tried and dropped: nothing
ran faster for it, and building it cost allocation. Running sync and async from a tree that can be executed is left to
the speed stage, with its measurements in `benchmarks/Lispish.Benchmarks/evaluator-baseline.md`.

## For the errors-found-early stage (E2)

`PartWalk` is not enough to report from. Three things to settle first:

1. **It cannot say what is wrong with a form.** An item beyond the parts is given as data, a part that is missing is
   not mentioned, and a list that was expected but not written is given as an ordinary item. `NativeShape` reports
   these for native forms with a walk of its own, so there are two.
2. **The scoping rules are written four times**: what a part binds, what a group passes on and when a late name is
   seen are in `ExpandParts`, `PartsAwait`, `SymbolResolver` and `CompletionScope` (`ByParts` and `Items`), and they
   differ. Expansion collects every name, to hide macros. The `await` search collects the names of forms, and those
   that `define` gives in a body. The resolver builds scopes, and binds a late name even if no item follows it, which
   `PartWalk` leaves out. Completion reads the text up to the cursor, and does not show a late name to the value before
   it is bound, even a function.
3. **`Server.BadForms` has its own walk** of the lists, for shape errors and a stray `await` in the editor.
   `lispish check` shows what the editor finds, so this is the walk to replace.
