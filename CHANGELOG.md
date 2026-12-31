# Changelog

## 0.8.0 - 2026-12-31

Types: typed parameters and results, shapes, generics and checks before a program runs. Some programs need changes: see https://lispish.bittercoder.net/upgrading.html#from-07

### Added

- A function can state rules between its arguments with `declare`: `only`, `require`, `limit`, `exactly-one`,
  `at-most-one` and `together`. A call that breaks one fails, the editor and `check` report it before running, and
  completion stops offering what a rule excludes.
- `(any? pred coll)` is `true` if `pred` is true of some item of the collection.
- Types can be computed from shapes and records with `Pick`, `Omit`, `Merge`, `Partial`, `Get` and `KeysOf`, chosen by pattern with `match-type`, and a
  function can say with `match-arg` what it returns for each value of a parameter. Editors show the worked-out type and
  complete the keys.
- `defconstraint` declares a constraint of your own, such as `(Integer :multiple-of 6)`, with its own doc and error text.
  It is exported and required like any name, and editors complete and describe it.
- `declare-dotnet` says whether a .NET type's members are `:pure`, `:reads` or `:effects`, and Lispish declares some of its
  own. A NuGet package can carry declarations for another library. Editors run a .NET method as you type only where
  Lispish, or a package that you trust in your own editor settings (`lispish.types.trustedPackages`), says it is pure.
- The editor and `lispish check` report a literal or a declared name that a parameter's type refuses, and a type that does
  not exist, in the words that running would use and with the same fixes. `(check form)` and `(infer expression)` answer at
  the REPL without running anything.
- Editors help with types and sets of values, in the language server, the Playground and the REPL, while the code is still
  being typed. Types, type operators and bounds complete after `:type`. A parameter that takes a set of values offers them
  at the argument, including the modes of built-ins such as `sharing-check` and calls through `spawn` and `child`, and
  parameter help lists them. Type operators have signatures and docs. Types are coloured as types.
- Lispish works out whether a function is pure, reads, has effects or is unknown: ask with `effect-of`, or insist with
  `(declare pure)`. Your editor warns of an effect in `dosync` that a retry would repeat, and runs a constraint's
  `:check` as you type where it is pure.
- `expect` checks a value against a type and names the item or key that doesn't fit, `matches?` tests it and narrows a
  name's type where it held, `explain` lists everything that doesn't fit, and `fits?` compares two types. The items of a
  lazy sequence are checked as they are used. A list, vector, dictionary or set remembers what it was found to fit, so a
  recursive function over typed items checks each of them once.
- Many special forms and macros now give the types of their parts, such as the `Boolean` test of `if` and `when`, in
  what `(signature name)` returns.
- A frame type can say its columns, as in `(Frame {:fruit String :units Int64})` or `(Frame Sale)`, and `expect` and typed
  parameters check them. The editor and `lispish check` work out the columns that each frame verb returns, complete them
  and report a column that isn't there. `LazyFrame` is now written `Plan`.
- Type variables: `defn`, `deftype` and `defunion` take `Name<A,B>`, and `(where-type A T)` holds one to a .NET type.
  `lispish check` and editors now follow types through `map`, `filter`, `reduce` and the rest, report values that can
  never fit, and show the worked-out types beside names and on hover. `lispish.results` has `Option` and `Result`.
- A union of records takes `(:members ...)`, which gives every case its methods, properties and interfaces. A method can
  `match` on `this`.
- Definitions can carry metadata. `defmeta` declares a key, a `(:meta ...)` clause gives it to a function, value, macro,
  record, union, enum, class, member, field or parameter, and `meta`, `meta-of`, `meta-keys` and `(names :meta key)` read
  it. Editors complete keys and their values and report ones that are wrong.
- `lispish check` and editors work out types through `let`, `if`, `cond`, `match`, `try`, `for`, `->` and calls of
  functions with no `:returns`, and narrow a name after `some?`, `nil?`, `matches?`, `if-let` and `match` patterns. A
  condition of a worked-out type that is never a Boolean is reported, as is a wrong call written directly in a `cond`.
  Completion, `(infer ...)` and `(unknowns)` use the same worked-out types.
- Signature help now says how a parameter is written. In the parameters of `defn`, `fn` or `defmacro` it shows
  `&optional`, `&key` and `&`, and inside `(name ...)` it shows where the default, description and `:type` go.
- `:returns T` after the parameters of `defn`, `fn`, `defn-async` and `defmacro` says what a call gives, and the result is
  checked. Signature help and doc cards show the result, the parameter types of the core library, and why a result is
  unknown. `(unknowns module)` lists what has no declared type, with a fix for each. `nil` is now refused for a .NET
  parameter or property that its assembly declares as never null.
- Types can describe what a value holds: shapes such as `{:city String}`, `(Optional T)`, `(Tuple A B)`, `(fn [A] B)` and
  containers such as `(List Int32 :min-length 1)`. `deftype` names a type. Errors name the item and key that do not fit, a
  misspelled key in a dictionary written at the call is reported, and editors complete the keys of a shape.
- `(signature name)` gives how a function, macro or form is called as data, with each parameter's name, kind and default.
  The signatures and argument counts of some built-in functions are now more accurate.
- Strict mode, turned on with `(strict)` in a file or `(:strict)` in `project.lsp`. `check` and the editor then report
  results that can't be told, unknown values given to typed parameters and a `match` that leaves a case out.
  `(strict-check my.module)` shows what it would report before you turn it on.
- `(types shop)` lists the types a module exports, a module takes `(:meta ...)`, and `doc` reads a `(:meta (doc ...))` on a
  value or an async function. Editors offer to add `:returns`, and `check` reports a field name that `with` is given and the
  record does not have. It also warns of a type that hides a built-in type and of C#'s `int`, `long`, `string` and `bool`
  as types.
- `doc` describes records, enums, unions, `deftype` names, metadata keys and .NET methods, with types, effect and where
  they are defined, and `signature` takes a .NET method. `types` takes `:implementing` and `:with`, `names` takes
  `:accepting` and `:returning`, `defrecord` takes a doc string, and editors complete the names these forms are given.
  The kind of a `deftype` name in `types` is now `:alias`.
- A macro's shape can give the types of its parts, so `lispish check` and the editor check and complete a call as you
  wrote it. `for`, `doseq`, `if-let`, `when-let` and `dotimes` now say theirs, and a shape that its macro contradicts is a
  warning.
- Parameters and `def` can declare a type, as in `(name :type String)`. A wrong value fails as the function is called, with
  the argument underlined. `defmethod` and `defclass` accept the same type names, and `type-of` and `(types)` list and
  name types.
- The functions of the core library have types. `doc` shows them, completion and signature help can use them, and
  `check` and the editor say when a literal or a declared value does not fit one, as in `(take "two" items)`.
  `reflect` shows where a .NET member may give or take `nil`, such as `(or System.String nil)`, and marks `params` and
  optional parameters. `Chan` and `Agent` can be written as types.
- The functions of `lispish.frames` and `lispish.duck` have types, which `doc` and `signature` show and `infer` uses, and
  `show-frame` has them too. `Frame`, `GroupedFrame` and `Plan` can be written as types.
- The functions for flows, channels, processes, supervisors, display, code formatting, records and unions have types, as do
  `cadr` and the other accessors. `doc`, completion and signature help show them, and `check` and the editor say when a
  literal or a declared value does not fit one. The `flow/map` family of functions now shows its parameter as `args`, and
  `mailbox->chan` shows `[tags] [n]`.
- A parameter can list the values it takes, as in `(theme :type (one-of :light :dark))`, and `defenum` names such a set as
  a .NET enum. A wrong value fails with the choices listed and the nearest one suggested. An enum's values are written as
  keywords, including a set of them for a `[Flags]` enum, and print that way, where a .NET enum printed as
  `#<System.DayOfWeek>` before. `values-of` lists them. The options of the built-in libraries declare their values.
- A case of a generic union can say which instance it makes, as in `(lit (n :type Integer) :as (Expr Integer))`. A value
  of another instance is refused, and `match` doesn't ask for a case that can't be the type it is given.
- Signature help says how the clauses of `try`, `select`, `receive`, `or-else` and `alts` are written, and the parts of
  `defrecord`, `defunion`, `defexception`, `defenum`, `defmeta`, `mutable-dict`, `property`, `event` and `constructor`.
  Completion in `defmeta` offers the targets of `:on`. In `receive`, `or-else` and `select`, one more clause is no longer
  shown as the optional last one.
- `(deftype Meters :distinct Double)` makes a type of its own: `(Meters 1.5)` makes a value, `(:value m)` reads it and
  `Meters?` tests for one. It passes as no other type, when run and in `check`, and C# sees a record struct.
- `(and A B)` is a type that takes a value that is both, such as two interfaces, two protocols, or the keys of two shapes.
  A combination that no value can be is an error where it is written.
- The .NET classes made for records and unions carry their Lispish types in a `LispishType` attribute, so that what .NET
  cannot say, such as a bound or a set of values, can be read from the class. C# code can apply the attribute too.
- `check`, the editor and strict mode now check the bodies of the members of records, unions, classes, `reify` and
  `extend`: the values given to typed parameters, keys and properties of `this`, and what a method returns. The editor
  completes members of a method's typed parameters. A method of a record that returns `void` is no longer reported as an
  unknown name, and nor is the type given to `typeof`.
- The editor now says how to write the vectors that bind names, such as those of `for`, `doseq`, `loop` and `using`,
  and the parameter lists of definitions, class members, protocols and `declare-dotnet`. It offers `:pure`, `:reads`
  and `:effects` after the `:effect` of `declare-dotnet`.
- Signature help now says how to write the options of `names`, `types`, `namespaces`, `reflect` and the `lispish.frames`
  verbs, the clauses of `flow`, `defserver`, `module` and `require`, and the parts of `fstr`, `$`, the threading forms and
  rules. It no longer shows that help on a function of your own that has the same name.
- Signature help now says how the names and values of `let` are written, and shows the parameters of `defgeneric` as it does
  those of `defn`.
- The checker knows what a pattern binds: in `(node left v right)` of a `(Tree Int32)`, `v` is an `Int32`. It also knows
  what a case of a generic union is made of, so `(some 1)` is a `(some Integer)` and `(none)` fits any `Option`.
- A protocol's name is a type, which takes whatever satisfies it. A `defprotocol` signature may give types to the
  parameters after the first and say `:returns`; they are checked on every call, and your editor checks `extend` methods
  against the result. `check` says that a value does not satisfy a protocol in strict mode.
- The checker knows more after a test, in both branches: after `(if (ok? r) ...)` the other branch knows `r` is an `err`.
  Strict mode reports a key, such as `(:v r)`, that only some cases of a union have.

### Changed

- A condition has to be `true` or `false`: `if`, `when`, `unless`, `cond`, `while`, `not`, `and`, `or`, `:when` and
  `:while` in `for`, and predicates such as the one `filter` calls. `nil` and other values are an error, when the code runs
  and, where the type is known, before it. Ask whether there is a value with `some?`, and take the first value that is not
  `nil` with `??`. `and` and `or` give a Boolean, except that a last operand that is a call is not checked, so that it stays a tail call. Frame
  expressions keep their own rule for `nil`. In `cond`, `:else` is the only keyword that stands for a test. `if-let`
  and `when-let` skip only `nil`, so `false` is bound. Binding the result of `println` with `def` or `let` is reported.
- Passing values to .NET has fewer gaps. A keyword names an enum member (`:read-write` is `ReadWrite`), a map converts to
  read-only dictionary interfaces, a type's implicit operators are used as in C#, and `case` matches members such as
  `System.DayOfWeek:Monday`. `check` and editors report a keyword that a function does not take, or takes twice. A list or
  set is no longer copied into a collection that .NET can write to, such as `List<T>`: make one with `new`, `cast` or
  `mutable-set`.
- A value of a .NET enum is now printed, listed and completed as .NET names it, such as `:Monday` or `:ReadWrite`, not
  `:monday` or `:read-write`. Enum values are accepted in any case, with or without hyphens, including those of a
  `defenum`, where `:dark-red` now names `:DarkRed`. A `defenum` can no longer have two values that differ only by case
  or hyphens.
- .NET attributes are written in `(:meta ...)`, which replaces `:attributes` in `defclass`, `definterface`, `reify` and
  `defendpoints`.
- Records and union cases are .NET classes, like C# records, so they can be passed to .NET, serialized and used as types
  in `defclass`. Read a field with `(:title book)` or `(.Title book)`: the `book-title` readers are gone. `defrecord`
  takes typed fields, `:struct` and `:members`, and `with` makes a changed copy.
- The Common Lisp module is removed, with its `,` unquoting, `#\a` characters and `#(...)` vectors. Write code in
  Lispish's own forms. A `require` no longer changes how the rest of a file is read.
- Importing two different types by one name is an error. A value after `:when` in a `declare` rule that the parameter
  cannot have is refused, `check` no longer says that a rule's word is not defined, and renaming a parameter renames it
  inside `declare`.
- Type arguments of a generic union are now checked all the way down when a program runs: a parameter of type
  `(Tree Int32)` refuses a tree that holds a string anywhere in it, and says where. Each value is looked through once.
- `lispish check` and the editor now report a `match` that leaves out a case of a union, at any depth, and warn about
  clauses that never run. The error shows the missing patterns, such as `(add (add _ _) _)`. Strict mode also asks for
  every member of a declared `(or ...)`, `Boolean`, list or .NET enum.

### Fixed

- `check` now reports a misspelled enum keyword such as `:seagren` for `:sea-green`, a wrong value in a step of `->` or
  `->>`, and mistakes inside a local function's call that is named `check` or `infer`. `(check ...)` looks inside `when`,
  `->` and `match`. A wrong enum keyword in `=` is shown at the comparison, not where the keyword was first written.
- `check` no longer reports a wrong type or number of arguments inside `throws?`, where a test writes such a call on
  purpose.
- Editor help now works while code is half written. A definition that does not parse no longer removes help from the rest
  of the file, and keeps its own signature. The language server now gives the same signature help as the Playground and the
  REPL, including just after typing `:` and inside an empty `()`, and no longer shows option descriptions in the signature
  line.
- The editor checks a file, completes and shows signature help with much less memory and work, above all in a file that
  calls names from its `require`s, and an evaluator allocates less as it starts.
- `lispish check` and the editor now refuse a function's result that can never fit its `:returns`, a parameterised type
  such as `(Vector Integer)` where another type is wanted, a record field or a `(list ...)` item of the wrong type, and a
  `->` step with the wrong number of arguments. `(strict)` checks a `match` inside a record, union or class member.
  `.GetType` works on lists, maps and other values of the language. A `(List A)` parameter is shown as written, an item of
  a `defenum` is named by it, a union whose `(:members ...)` fail can no longer be made, and argument-rule hints and VS Code
  completion accept any spelling of an enum value.
- `(signature name)` gives the whole name of a part of a form that may be left out: `else` of `if` was shown as `lse`, and `body` of
  `when` as `[body...]`, taken for a part that had to be given.
- The browser REPL suggests and explains what you have defined in it. Completion, signature help and value hints there had
  known only the built-in names.
- The terminal REPL now completes the values of a key inside a dictionary that a shape describes, as editors and the
  Playground do.
- An error about an enum, class or interface inside a shape or collection type now names it as written, such as `Size`,
  without an internal number after it.
- `check` and the editor no longer call `one-of` or `suggest` undefined in the type given to `matches?`, `explain`,
  `fits?` or `values-of`, or `object` in `cast`.
  Nor do they count a `(:meta ...)` on a macro call as an argument too many.
- `meta` gives nil for an enum or union with no metadata, and `(names :meta key)` lists unions. `unknowns` no longer lists the
  test that `defunion` makes. A doc string on a `defunion` is refused with a clear message. The options of `names`,
  `types`, `reflect` and `meta-keys` complete.
- A type's bound that can't be applied, such as `(Integer :max limit)`, is now reported where it is written. A typed `def`
  is no longer taken for a function by the editor, `&key (mode :type "description")` is again a default of `:type` with its
  description, and a variadic function with types keeps its hash after `recur`.
- The editor and `check` now use the types of the modules that ship with Lispish, such as `lispish.frames`. Hover,
  completion and signature help show what `f/column` takes and gives, and `(f/column 5 :a)` is reported before it runs.
- Signature help now shows the fields of a union's cases, such as `(results/Ok (value :type T))`, and of a record or case
  from another file. `check` no longer reports a module's generic type, such as `(results/Result Integer)`, as a bad type.
- A `match` pattern can name any type, such as `(Integer n)`, `(Keyword k)` or a name from `deftype`, so the clauses that
  `lispish check` offers to add now run. `check` and the editor report a type that no value can be, such as
  `(and String Integer)`, as an error.
- A record or union case field typed as an enum now holds the enum's value, as a parameter does, so `match` takes it
  however the keyword was spelled. An enum value finds the keyword key that it is written as in a map or set.
  `lispish check` and the editor now report items of a vector, set or map that can never fit, including ones built by
  `list`, `vector`, `set` and `hash-map` and ones whose type has to be worked out, as well as wrong values for union case
  fields and `with`. A `:returns` is checked against a vector, set or map result, and in `defn-async` and generic functions.
  A `defenum` value is written by `str` and `println` as `defenum` writes it, such as `:large`, not by its .NET name.
- A union's name is exported and referred like any other name, so `(require lispish.results :refer (Result))` lets
  `Result` be written as a type, and `check` knows it too. A field of a generic union can name it applied, as in
  `(Tree A)`, and unions in one file can name each other.

## 0.7.0 - 2026-12-30

Editors list, complete and describe the named options of functions.

### Added

- Inside `:implements` and `:extends` in a `defclass` or `reify`, editors now offer the members of the interface or base
  class, and show what each one takes and returns. The members an interface still needs are listed.
- Editors show `&key` parameters as options with their defaults, such as `[:port 80]`, mark the one being written and
  complete their keywords.
- A `&key` parameter can be described, as in `(port 80 "the port to use")`, and the documentation shown in editors and by
  `doc` lists the descriptions. The library's options have them.
- A function can take `& options` before `&key`, to get the pairs as a list as well as by name.

### Changed

- How a call of `spawn`, `spawn-link`, `spawn-monitor` or `child` is written now shows the parameters of the function
  given to it, including what a `defserver`'s `init` takes.
- Library functions that take options, such as `supervisor`, `f/bar` and `flow/graph`, now declare them by name, so editors
  list them with their defaults and complete them. `forward`, `flow/graph` and the flow pictures now report a misspelled
  option, which they ignored before. The other functions word an unknown option as "unknown keyword".

### Fixed

- A `&key` keyword with no value is reported at that keyword, and `check-arg` on a `&key` parameter points at the value
  that was given for it.
- The Try It! page no longer says it needs JavaScript while it loads. It shows a spinner instead, and another while the
  runtime downloads.

## 0.6.7 - 2026-12-29

Transactions that can wait, a debugger that opens up values, and more examples to try.

### Added

- `commute!` changes a tref when the transaction commits, so that transactions that all add to one total, or `conj` onto
  one set, don't make each other run again.
- `or-else` can end with `(after milliseconds body...)`, to give up on a `retry` that has waited too long.
- Transactions can wait. `(retry)` in a `dosync` runs it again once a tref it has read changes, `(or-else a b)` tries `b`
  when `a` retries, and `(await (dosync-async ...))` waits without holding a thread.
- The Playground's "Lisp in ten seconds" panel can be dismissed with its cross, and stays dismissed.
- The top bar of the site links to the source code on GitHub.
- The editor's doc card marks old forms such as `define` as obsolete, and names that are deprecated as deprecated, and says what to write instead. Deprecated names are suggested after other names.
- The Try It! page has a **More examples…** button, with programs on pipelines, pattern matching, macros, data frames,
  charts, .NET, LINQ, reflection, classes, actors, supervisors, channels, transactions and more.
- The Playground has examples of waiting inside a transaction, and of transactions that don't get in each other's way.
- `(dosync :isolation :snapshot ...)` checks only the trefs a transaction changes, so one that reads many of them isn't run
  again when others change them.
- `lispish.stm` is a built-in module with a queue and a semaphore that wait inside transactions, so that taking from one can
  be a single change with others.
- `(tref-conflicts t)` says how many times transactions have had to run again because `t` changed, to find the trefs they
  contend for.

### Changed

- The browser's Apply fix button has an icon, more room around it, and a tooltip that says what pressing it does.
- Completion lists the internal helpers whose names start with `%` after everything else.
- The CSS classes of the browser editor's popups have new names. If you style them, `lispish-signature` is now
  `lispish-signature-line`, the examples under it are now in the signature panel, `lispish-completions` is `lispish-suggestions`, `lispish-completion-docs` is
  `lispish-doc-card`, and `lispish-preview-*` is `lispish-doc-card-*` or `lispish-kind-badge`.
- The Playground's help dialog is wider and has more room between its parts, and the REPL example in it is coloured as the
  REPL colours it.
- The Playground's REPL is taller, and its output grows as it fills, up to what the window has room for.
- The Playground's REPL has a faint dotted line and more room between one input's output and the next input.
- In the browser's editor, how a call is written now shows just below the cursor while you type in it, with its
  documentation beside it and the calls around it, joined as a staircase. Click one of those to read about it, and press Esc to close the panel.
- The site's Playground page is now called Try It!. Its Playground/REPL switch is labelled, and `?mode=repl` or
  `?mode=playground` in the address opens it in that mode.
- In the Playground and the VS Code debugger you can open .NET queues, stacks, linked lists, sorted, immutable and frozen
  sets, and immutable and frozen dictionaries. Sorted sets and dictionaries are listed in their own order.
- The VS Code debugger opens records and lazy sequences, showing only what a sequence has already produced. .NET
  dictionaries, lists, arrays and sets open into their entries and items instead of their properties.
- The Playground's Variables and Watch panels show values as trees that you can open, with their keys, items and fields.
  Hover a row to watch a part of a value, or to open it in a popup as a table or laid out over several lines.

### Fixed

- In the browser's editor, the documentation shown for a function or macro that your program defines now includes its doc
  string and the line it is on.
- Signature help now marks the right part when an optional one is left out, such as the body of a `defn` without a doc
  string.
- The Playground's debugger colours values as the editor colours code. A quoted form shows as `'x` rather than
  `(quote x)`, and a `#(...)` function keeps its form.
- In the browser's editor and the REPL, a name from a module that ships with Lispish, such as `f/bar` after
  `(require lispish.frames :as f)`, is now completed and shows how it is written before the `require` has been run.
- `(.Sum items f)`, and `.Average`, `.Min` and `.Max` with a function, no longer need the function cast to a delegate type.
  They failed with "More than one method fits".

## 0.6.6 - 2026-12-29

Transactions, and a Playground with a debugger in the browser.

### Added

- The web REPL page is now the Playground. Write a program, run it, or step through it in a debugger that goes backwards
  as well as forwards, with breakpoints, watches and a view of flows. The REPL is its second mode.
- Software transactional memory. `(tref value)` makes a value that `(dosync ...)` changes with `swap!` and `reset!`, so
  that several values change together or not at all. Transactions are serialisable, and sends to agents and processes wait
  for the commit.
- The container images also come built on .NET 10. Add `-net10.0` to a tag, as in
  `ghcr.io/bittercoder/lispish:0.6-net10.0`. `lispish upgrade` keeps the ending when it names the images to change.
  On .NET 10, `lispish new` writes a `Dockerfile` that uses them.

### Changed

- Parinfer is always on in the browser's editors. Its checkbox is gone, as are the Evaluate, New line and Format
  buttons; the keys do the same, and a `?` button lists them.
- The REPL's prompt is `> `, and `. ` for a line that continues, in the terminal and in the browser.
- The suggestions in the browser's editor now have a clearer preview: a label for what the name is, its signature and an
  example in the editor's colours, and its documentation with code picked out.
- Every form and macro now shows how it is written, with examples, in the browser's suggestions and under its editor.
  Macros such as `match`, `select` and `$` show the parts of a call instead of `& clauses` or `& parts`.
- In the browser, the signature of the form that the cursor is in now shows at every place inside it, strings and names
  included, with examples under it. Local names in the suggestions say that they are local and show the line that declares
  them.
- The suggestions' preview in the browser shows calls with and without the parts that can be left out, and what each
  returns, such as `(if false "yes")` returning `nil`. The documentation of those names now says what happens without them.

### Fixed

- With the .NET 11 SDK, a package version that can't be read, such as `"1.x"`, is now named in the error.

## 0.6.5 - 2026-12-28

### Added

- A macro's shape can say that names are bound one after another, with `(:in-turn name value)`. `for`, `doseq` and `loop`
  declare theirs this way, so editors and `lispish check` follow the names they bind. See
  [Names bound in turn](https://lispish.bittercoder.net/macro-shapes.html#names-bound-in-turn).

### Changed

- A misspelled modifier, such as `:whn` in a `for`, now gets a suggestion of the one you meant.

### Fixed

- The formatter indents a macro's `body` part when the shape has only one of them.
- `recur` now works in an async function when a macro produces it.
- `recur` in a `receive` clause now goes round the loop. It used to return a function.

## 0.6.4 - 2026-12-28

This release closes gaps for people who know Clojure.

- **Destructuring.** `let`, the parameters of `defn`, `fn` and their async forms, `for`, `doseq` and `loop` take vector
  and map patterns, with `&`, `:as`, `:keys`, `:strs` and `:or`. See
  [Destructuring](https://bittercoder.github.io/lispish/destructuring.html).
- **Loops.** `loop`, `recur` and `for` are new. `doseq` takes several bindings, and `:when`, `:let` and `:while`.
- **Collections.** `conj` adds to vectors, lists, maps, sets and `nil`. `assoc` replaces an item of a vector. `get`
  reads vectors and strings by index. `nth` takes the collection first, as `(nth xs 1)`, and still accepts the index
  first. `remove`, `mapcat`, `vec`, `take-while`, `distinct` and `sort-by` are new.
- `pr-str` takes any number of values.
- **Import.** `(import System.Collections.Generic.List<>)` lets you write `(new List<int>)`.
- **State.** Atoms take watches and validators. Agents are new, with `agent`, `send`, `send-off`, `await`, `await-for`
  and error handling. See [Atoms and agents](https://bittercoder.github.io/lispish/atoms.html).

### Changed

`set` now takes one collection, as in Clojure: `(set [1 2])` is `#{1 2}`. It used to take the items. Where you wrote
`(set 1 2)`, write `#{1 2}` or `(set [1 2])`.

## 0.6.3 - 2026-12-27

- `lispish` and `lispish-web` now install with the .NET 10 SDK as well as the .NET 11 SDK. Each installs a build for its
  own .NET. The .NET 10 build can't define a union of .NET types or a closed class. The container images stay on
  .NET 11.
- Giving a parameter of `defn` or `fn` a type, as in `(x int)`, now reports an error that shows how to check the type instead.
- A function held in a generated name, such as one that `match` takes from a list, is no longer shown as `item__29` in
  errors, traces and printed values.

## 0.6.2 - 2026-12-27

- `flatten` now looks inside vectors, as it does in Clojure. `(flatten [[1] [2]])` returns `(1 2)`. It used to return
  `([1] [2])`.

## 0.6.1 - 2026-12-27

- The VS Code extension is published to the Marketplace, as `bittercoder.lispish`. It needs `lispish` 0.6.0 or later.
- Looking at variables while debugging no longer hangs the debugger. A lazy sequence that hasn't been read is shown as
  `(...)`, so looking at it doesn't run your code.
- Evaluating an expression that needs a sequence the stopped code is still producing now says so, where it used to hang.

## 0.6.0 - 2026-12-27

Lispish code is now written much as Clojure is: `def`, `defn` and `fn`, names bound in `[ ]`, and `~` to unquote.
It's a clean break. Code written for 0.5 has to be changed before it runs.

### Upgrading from 0.5

A project that says `(:lispish "0.5")` doesn't run on 0.6. Install the 0.6.0 tools, run `lispish upgrade` in the
project, then `lispish check` and `lispish test`. Change the image tags in your Dockerfiles from `:0.5` to `:0.6`;
`lispish upgrade` lists them. See [Upgrading](https://bittercoder.github.io/lispish/upgrading.html#from-05).

| In 0.5 | In 0.6 |
| --- | --- |
| `(define x 1)` | `(def x 1)` |
| `(define (add a b) (+ a b))` | `(defn add [a b] (+ a b))` |
| `(define-async (f a) ...)` | `(defn-async f [a] ...)` |
| `(lambda (x) x)`, `(=> x x)` | `(fn [x] x)` |
| `(async-lambda (x) x)` | `(fn-async [x] x)` |
| `(let (x 1) x)`, `(let ((x 1)) x)` | `(let [x 1] x)` |
| `(defmacro m (x) ...)`, `(doseq (x items) ...)` | `(defmacro m [x] ...)`, `(doseq [x items] ...)` |
| a list of names, parameters or fields in any other form | the same names in `[ ]` |
| `,x` and `,@xs` in a template | `~x` and `~@xs` |
| `#(1 2)` | `[1 2]` |
| `#\a` | `\a` |

`lispish check` shows most of these, with what to write. An old literal, such as `#\a`, stops the reading of its
file, so run it again after you fix one. It can't find every change:

- A comma is now whitespace, so `` `(f ,x) `` holds the name `x`. Change `,` to `~` before you upgrade.
- `#(...)` is now a function. Look for any that were vectors.
- Vectors print as `[1 2 3]` and characters as `\a`. Change code or tests that compare printed values.

A library package that holds modules and was made for a Lispish before 0.6 doesn't load. If you wrote it, run
`lispish upgrade` in its folder, change what `lispish check` shows and run `lispish pack`. If you didn't, ask for a
version made for 0.6.

A file that requires `lispish.common-lisp` keeps the old ways. C# that passes code to the evaluator has to use the new
ones too.

### Added

- Keywords and immutable maps, sets and vectors are functions, as in Clojure: `(:name user)`, `(user :name)`,
  `(map :title books)`. See [Looking things up](https://bittercoder.github.io/lispish/keywords.html#looking-things-up).
- `[a b]` is a vector, `~x`, `~@x` and `@x` are short for `unquote`, `unquote-splicing` and `deref`, and `\a` is a
  character. A name can no longer start with `~`, `@` or `\`, or hold `[` or
  `]` other than as an array type's `[]`, unless the file requires `lispish.common-lisp`.
- A top-level `(require lispish.common-lisp ...)` changes how the rest of the file is read: `~` and `@` are ordinary
  characters. In the REPL and the playground, this lasts for later entries too.
- The formatter, Parinfer, completion, signature help, highlighting, the language server and the VS Code grammar
  understand the new syntax. The language server indents new lines and formats on a closing bracket in vectors and maps
  too.
- `#(f % %2 %&)` is a function, as in Clojure: it's short for `(fn [a b & more] (f a b more))`. `%` and `%1` are the
  first argument, and `%.Length` reads a .NET member of it. See
  [Short functions](https://bittercoder.github.io/lispish/lambdas.html#short-functions).
- `lispish upgrade` says that the syntax changed when it moves a project or library from before 0.6.

### Changed

- **Breaking:** the old ways of writing are now errors that say what to write, and editors offer to rewrite most of
  them. Write `def` or `defn` for `define`, `defn-async` for `define-async`, `fn` for `lambda` and `=>`, and `fn-async`
  for `async-lambda`.
- **Breaking:** names are bound in a vector, as in `(let [x 1] x)` and `(defn add [a b] (+ a b))`. A list there is an
  error, and so is a `(name value)` pair in a list of its own.
- **Breaking:** a comma is whitespace, as in Clojure. `~` and `~@` unquote, so a template written with `,x` now holds
  the name `x` and no error is raised. Change them before upgrading. Generic type names such as
  `Dictionary<String,Int32>` keep their commas.
- **Breaking:** `#(1 2)` is no longer a vector: it's a function. Write `[1 2]`. `#\a` is written `\a`.
- Files that require `lispish.common-lisp` keep all of the old ways. A list of names that's built with `list` or `cons`
  is still taken. An old name that's quoted in the code, as in `(list 'define 'x 1)`, is refused.
- A native form of an extension shows the groups that bind names with `[ ]`, and takes a vector there. An extension
  built for an earlier version still loads.
- **Breaking:** a library package that holds `.lsp` modules and says it was made for a Lispish before 0.6 is refused.
- `lispish check` and editors report the old ways of writing as errors.
- Unquoted forms print as `~x` and `~@x`.
- Vectors print as `[1 2 3]` and characters as `\a`, everywhere a value is shown, including in Common Lisp files.
- Errors, hints, signatures, the library's definitions and what `macroexpand` shows of it are written with the new
  forms. A macro whose shape is written with vectors says that an argument is not a vector, rather than not a list.
- `lispish new` makes projects written with `def`, `defn` and vectors.
- The formatter takes `{` and `}` for brackets, so `{ :a 1 }` is formatted as `{:a 1}`.
- The debugger reads expressions and breakpoint conditions with the reader of the file it's stopped in.
- In `lispish.common-lisp`, a `defun` or `defparameter` with something that isn't a name, and a `defun` with no body,
  report it with Common Lisp examples.
- An error in the code between the braces of `$` underlines the template string rather than the whole call.

### Fixed

- An error in a list, vector, map or set literal inside a `$` template is reported on the line of the `$`, and the
  language server checks the forms inside vector, map and set literals.
- Editors count a set, `#{...}`, as one argument, and format one when you close it.
- Parinfer no longer moves the `]` of an array type such as `System.Byte[]` to a later line.
- The language server keeps a macro template's `@` when it expands a call, and reports a flow clause written with
  `[ ]` or as anything else that isn't a list.

## 0.5.3 - 2026-12-27

The `lispish` tool now has what an editor needs: the language server and the debugger. Editors also know the names that a
library's C# adds. Programs behave as they did on 0.5.2.

### Changed

- The language server and the debug adapter are part of the `lispish` tool, as `lispish lsp` and `lispish dap`. You no
  longer build them from a source checkout. The `lispish-lsp` and `lispish-dap` projects are gone: if your editor runs
  one of them, run `lispish` with `lsp` or `dap` instead. The VS Code extension does this by default.
- On Windows, `lispish` installs as `lispish.cmd`, which the VS Code extension starts.

### Fixed

- In a library's folder, the editor no longer reports the names that the library's C# adds as undefined. It reads them
  from the last build, and reports no undefined names until there is one.
- The editor completes the names that an extension lists.
- A debugged program's last line is shown when it has no line end.
- A debugged program that reads standard input, or that starts a program that does, no longer breaks the debug session.
  Both find it empty.
- The VS Code extension's live flow panel draws a flow under the debugger. The debugger cut the diagram at 300
  characters, so the panel said it could not draw the graph. Node labels and error messages are no longer cut either.

## 0.5.2 - 2026-12-27

Calls to .NET are faster. Programs behave as they did on 0.5.1, and there is nothing to change in your projects.

### Changed

- Calling .NET members is faster. A program that does little else takes about a quarter less time and allocates a third
  less.

## 0.5.1 - 2026-12-27

`lispish` starts faster and programs allocate less. Programs behave as they did on 0.5.0, and there is nothing to
change in your projects.

### Changed

- `lispish` and `lispish-web` are compiled ahead of time, in the tools and in the container images, so they start
  faster: running a file takes about 40% less time, and a new web project answers its first request in about half. Each
  tool now has a package for each platform, such as `lispish.linux-x64`, and `lispish.any` for the rest. You install
  the tools as before. The downloads are larger: about 3.6 MB for `lispish` and 45 MB for `lispish-web`.
- A GitHub release has `lispish.any`, `lispish-web.any` and `lispish.abstractions`. The packages for each platform are on
  NuGet.org.
- Programs allocate less. Async code allocates about 40% less, and code that uses `.Member` or `Type:Member` allocates
  up to 40% less.
- Function calls and `let` allocate less. Programs that make many of them allocate up to 55% less and run a little
  faster.

## 0.5.0 - 2026-12-27

Lispish libraries can be NuGet packages: `lispish new library` makes one and `lispish pack` packs it. `lispish check`
and the editor report more mistakes before a program runs.

### Upgrading from 0.4

A project that says `(:lispish "0.4")` doesn't run on 0.5. Install the 0.5.0 tools, run `lispish upgrade` in the
project, then `lispish check` and `lispish test`. Change the image tags in your Dockerfiles from `:0.4` to `:0.5`;
`lispish upgrade` lists them. See [Upgrading](https://bittercoder.github.io/lispish/upgrading.html).

`lispish check` may report mistakes in a program that it passed before.

### Added

- A NuGet package can be a Lispish library. It holds `.lsp` files as resources named `lispish/...`, and a project that
  lists the package requires their modules. A package with no C# needs only a `.csproj` and `dotnet pack`. `lispish`,
  `lispish-web`, `check`, `test`, `publish`, the debugger and the language server see the modules. See
  [Libraries in packages](https://bittercoder.github.io/lispish/libraries.html).
- A library can carry a C# extension, named with `[assembly: LispishExtension(typeof(...))]` from
  `lispish.abstractions`. The attribute can list the names that the extension adds, for editors.
- A package's modules are named after its id in lower case (`Acme.Strings` holds `acme.strings` and what is under it),
  and names that start `lispish.` stay reserved. `lispish restore` and loading refuse a package that does otherwise, and
  `lispish check` in a library's folder warns before it is packed.
- `lispish new library` and `lispish new extension` make a library that passes its tests as it is made, the second with a
  C# extension.
- `lispish pack` makes a library's `.nupkg` once it loads, checks with no errors and passes its tests. `lispish test`,
  `check` and `upgrade` work in a library's folder. See
  [Making a library](https://bittercoder.github.io/lispish/making-libraries.html).

### Changed

- `lispish check` and the editor report more of what would fail when a program runs: every built-in form that isn't
  written as it has to be, `await`, `<!` or `>!` where they can't wait, and wrong argument counts for functions with
  optional parameters. Both word a wrong argument count and a badly written form as running the program does.
- `lispish check` is much faster on large files.
- `lispish check` and the editor no longer report a wrong argument count for a call that runs, such as one that leaves
  out an `&optional` parameter, is given a vector, or uses `count` inside a data frame verb. The editor no longer
  reports the words of `project.lsp` as undefined names. Neither reports what is written for a name that may be a macro
  from a file or a package that can't be read.

## 0.4.0 - 2026-12-26

Macros can declare their shape, and .NET libraries can extend Lispish through the new `lispish.abstractions` package.

### Upgrading from 0.3

A project that says `(:lispish "0.3")` doesn't run on 0.4. Install the 0.4.0 tools, run `lispish upgrade` in the
project, then `lispish check` and `lispish test`. Change the image tags in your Dockerfiles from `:0.3` to `:0.4`;
`lispish upgrade` lists them. See [Upgrading](https://bittercoder.github.io/lispish/upgrading.html).

A `(declare ...)` at the start of a macro's body is now read as a declaration, unless the program defines its own
`declare`.

### Added

- A .NET library can be written as an *extension*, `ILispishExtension`, and given to an evaluator with `Use`. It adds
  functions, async functions, native forms and Lispish of its own, keeps its state per evaluator and is disposed with
  it. `EvalException.BadArgument` and `BadValue` refuse an argument as a built-in does. lispish-web's forms are now an extension,
  `LispishWebExtension`. See [Writing an extension](https://bittercoder.github.io/lispish/extensions.html).
- A new package, `lispish.abstractions`, is what an extension references: the values, errors, native forms and extension
  API, without the interpreter. It targets .NET 10. `LispishHost` has `IsFunction` and `ToDotNet`, and every value has
  `IsTruthy`. Lispish refuses to load a package that needs a later `lispish.abstractions` than its own.
- `(declare (shape ...))` in a macro says how a call of it is written. A call that doesn't fit is reported as one of a
  built-in form is, and `lispish check`, completion, signature help, the outline, rename and the formatter read the
  shape. `when`, `unless`, `while`, `dotimes`, `doseq`, `doseq-chan`, `if-let` and `when-let` declare theirs, so their
  errors and their `doc` signatures are written that way now.

### Changed

- For .NET hosts: `NativeForm` is now a class rather than a record, so it can't be copied with `with`. It has a base
  class, `Form`, which the built-in forms share. `LispishWeb.Start` and `FlowEndpoints` take a `LispishHost`, which
  `Evaluator` is.
- For .NET hosts: the values (`SExprBase` and the common kinds of it), `EvalException`, `Diagnostic`, `Fix`,
  `NativeForm` and the extension API moved from `Lispish.dll` to `Lispish.Abstractions.dll`, with the same names and
  namespace. A host that builds Lispish from source needs no change for the move.
- For .NET hosts: the kinds of value are sealed, and nothing outside Lispish can derive from `SExprBase` or `AtomBase`.
  Public constructors and methods of the types that moved have overloads in place of optional parameters, so a call that
  named one and left out another before it, as `Fix.Replace(at, code, confidence: c)` did, now gives each in order. `Symbol`, `Label`, `Diagnostic` and `FormPart`
  no longer deconstruct.

## 0.3.0 - 2026-12-26

Most special forms are now ordinary names, which a program can define for itself. See **Changed**.

### Upgrading from 0.2

A project that says `(:lispish "0.2")` doesn't run on 0.3. Install the 0.3.0 tools, run `lispish upgrade` in the
project, then `lispish check` and `lispish test`. Change the image tags in your Dockerfiles from `:0.2` to `:0.3`;
`lispish upgrade` lists them. See [Upgrading](https://bittercoder.github.io/lispish/upgrading.html).

### Added

- `<!!` and `>!!` take from and put on a channel, blocking the thread while they wait, so they work in any function.
- The editor knows the names that a top-level `import` gives to types: completion, also of members after `Alias:` and
  `Alias.`, hover, go to definition, references, rename, the outline and colouring, in the file and in files that
  `require` it.

### Changed

- Most special forms are now ordinary names. Only `quote`, `quasiquote`, `unquote`, `unquote-splicing`, `module`,
  `needs`, `if`, `do`, `define`, `set!`, `lambda`, `defmacro`, `try`, `throw`, `await`, `require` and `import` are
  reserved. `lisp/name` means the built-in `name`, whatever the program has defined.

  This can change what an existing program does:
  - Binding a reserved name is now an error. A local or parameter called `do`, `needs`, `module` or `import` used to be
    allowed.
  - A definition, local or parameter named after another form is now what a call of that name calls. `(define (and a b)
    ...)`, or a parameter named `new`, `cast` or `types`, used to leave `(and ...)` or `(new ...)` meaning the
    form. Rename it, or write `lisp/new` where you mean the form.
  - `defmacro` can now take the name of a form that isn't reserved. It was an error.
  - In a column expression, your own `col`, `lit` or `desc` is now called in place of the column syntax.
  - After `(require lispish.common-lisp :refer (let cond))`, the templates of your own macros mean Common Lisp's `let`
    and `cond` too. Write `lisp/let` or `lisp/cond` in a template that uses Lispish's.
  - Names that start `lisp/` can't be defined, and `require` can't use `lisp` as an alias.
- The editor warns, as `shadowed-form`, when a program hides a built-in form.

### Fixed

- A mistake that stops a macro expanding, in code that awaits, is now reported as that mistake. Writing
  `(receive (:a x) x)` said "Not in an async function".
- A pattern such as `(:a x)` now says to write `(list :a x)`.
- `reflect` and `import`, when a macro's template writes them, read a type alias where the macro is defined, as `new`,
  `cast` and `typeof` do.
- `new`, `cast`, `as` and `typeof` in a macro's template now find a type alias or a class that the macro's expansion
  defines where it is used, as `reflect` and `import` do, inside a function as well. It was "Unknown .NET type".
- So do the other places that name a type: `Name:Member` and `Name.Member`, `catch`, `mutable-set` and `mutable-dict`,
  `defclass`, `definterface`, `reify`, `defexception`, `defunion`, type arguments such as `.OfType<Name>`, the
  extension methods that an `import` brings, `defmethod` and `match` with a record. A name that a module's macro writes,
  as in `Name.Member`, is read in the module.
- Completing after a value such as a `List`, which has a method that returns a nested generic type, failed in the
  editor with an internal error.
- A package that can't be restored with the .NET 10 SDK no longer has `error : ` in front of the reason.
- An error in a process that had read more than 1,791 files, or versions of files, could be shown in the wrong file or
  fail while being shown. There is now room for 7,932.
- `(method Name (this) Type)` in a `definterface`, which is how `defclass` writes a method, now says how an interface
  writes it.
- `as` with a ref struct, such as `System.Span<System.Int32>`, or with `System.Void`, and a value that doesn't fit, is
  now a Lispish error that points at your code. It showed .NET's message about `Nullable`.
- The error for `(import X)`, where `X` is not a namespace, points at `X` and says what to write.

## 0.2.2 - 2026-12-26

`lispish` and `lispish-web` are now on NuGet.org.

### Fixed

- The errors for a `module` or `needs` that is out of place, and for a `,@` with nothing to splice into, no longer say
  things that are untrue when the form was typed in the REPL or nested in another form.

## 0.2.1 - 2026-12-26

### Fixed

- `lispish check`, `publish` and the editor report undefined names, and other mistakes, in the body of an endpoint,
  a `service`, a `go` block, `defserver`, `receive`, `select`, `match`, a flow and other forms that have a body.
- `lispish upgrade` says when the files in `tests/` have no `deftest`, so `lispish test` would find no tests. The
  error that `lispish test` gives for this says how to write them.
- Running a file that only holds tests and definitions, as `lispish tests/app.lsp`, is now an error that names
  `lispish test`. It exited 0 having tested nothing.
- `lispish help` and `lispish help upgrade` work, as does `--help` after a command. A word that is neither a command
  nor a file is reported as such, rather than as a file that can't be found.
- A failed `is` shows the expected and actual values once. `raise-error` has an `:explanation` option, which sets the
  paragraph shown in place of the message.
- `lispish fmt` lays out `project.lsp` as `lispish new` writes it, with each clause indented two spaces.
- `lispish fmt` with no files, typed at a terminal, says that it is reading standard input.

## 0.2.0 - 2026-12-26

### Upgrading from 0.1

A project that says `(:lispish "0.1")` doesn't run on 0.2. Install the 0.2.0 tools, run `lispish upgrade` in the
project, then `lispish check` and `lispish test`. Change the image tags in your Dockerfiles from `:0.1` to `:0.2`;
`lispish upgrade` lists them. See [Upgrading](https://bittercoder.github.io/lispish/upgrading.html) and
[Installing a release](https://bittercoder.github.io/lispish/installing.html).

### Added

- `lispish new console` and `lispish new web` make a project with a test and a Dockerfile.
- `lispish check` reports mistakes without running the program.
- `lispish test` runs tests written with `deftest` and `is`, from the new `lispish.testing` module.
- `lispish upgrade` moves a project to the version of Lispish you have.
- `lispish publish` makes a folder that runs with no .NET SDK.
- `lispish-web` has `check`, `test` and `publish` too. Publish a web program with `lispish-web publish`, because
  `lispish publish` refuses it.
- `deprecate` keeps an old name working and warns its callers. The editor warns at each use and can write the
  replacement.
- The editor reports a `require` or `load` of a file that isn't there.

### Changed

- `lispish fmt` passes over hidden files and folders, `bin`, `obj`, `node_modules` and published folders when you give
  it a folder. It reports a folder that it can't read.
- `new`, `check`, `test`, `upgrade` and `publish` are now commands of `lispish`. To run a file or folder with one of
  those names, write it as a path, such as `./test`. The same goes for `check`, `test` and `publish` with
  `lispish-web`.
- `await` now works in the arguments of `raise-error`, `check-on-error`, `names`, `namespaces`, `types`, `reflect`,
  `require`, `extend`, `raise-event`, `macroexpand` and `reify`.
- `macroexpand-all` now expands macros in class, interface and union methods, `reify`, attribute arguments, constructor
  bases, `catch` patterns and parameter defaults. It leaves names and data, such as a `:refer` list, as they are.
- `lispish restore --locked` no longer says that it wrote the lock file.
