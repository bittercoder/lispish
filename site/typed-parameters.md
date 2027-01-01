# Types on parameters

A parameter written `(name :type T)` only takes values of the type `T`. A wrong value fails as the function is called,
with the argument underlined and the declaration shown.

```lisp
(defn greet [(name :type String)]
  (str "Hello " name))

(greet "Ada")
;=> "Hello Ada"
(greet 42)
;error> name must be String, but was given 42, an Integer
```

[Types](types.md) are optional, and you can write one on any of the parameters of `defn`, `fn`, `defn-async` and `defmacro`. `def`
takes one too, as in `(def (port :type Int32) 8080)`, and checks the value it binds, and any that `set!` gives it later.

## What a function returns

Write `:returns` and a type after the parameters to say what a function gives back. It goes on `defn`, `fn`,
`defn-async` and `defmacro`, and the result is checked each time:

```lisp
(defn total [(prices :type (List Int32))] :returns Int32
  (reduce + 0 prices))

(total (list 2 3))
;=> 5
```

For `defn-async` it is the type of what `await` gives. For a macro it is the type of what a call of it gives.

In an editor, the "Add :returns" action writes it for you where the last form is a literal, or a call of a function
in the file that says what it returns.

## Known and unknown

Signature help and editor doc cards say how sure a result is. `doc` shows a result only when it is known:

| They say | It means |
| --- | --- |
| `Returns Int32.` | The type is declared, so a call that uses it wrongly is reported before running. |
| `Returns (where ...), checked when it runs.` | The type has a `where` test, which only running can answer. |
| `Returns: unknown until it runs, ...` | Nothing declares it. |

`(unknowns)` lists what has no declared type in what you have defined, and `(unknowns my.module)` in a loaded module.
Each entry says what to write. Those that Lispish can work out come first:

```lisp
(defn answer [] 42)

(:fix (first (unknowns)))
;=> "Write :returns Integer after its parameters."
```

## .NET and nil

.NET says which of its parameters and properties take `null`. Lispish refuses `nil` for one that does not, so
`(new System.Uri nil)` fails at the call. An assembly that says nothing takes `nil` as before.

## Before it runs

Your editor and [`lispish check`](tools.md) report a value that can't fit, in the words that running would use. They
judge what is written out, such as `"ten"` or `:lihgt`, names whose type you declared, and what can be worked out, such
as each item of `[1 (name)]` where `name` returns a `String`:

```lisp no-run
(defn wait [(seconds :type Integer)] seconds)

(wait "ten")   ; error: this is a String
```

They say nothing where they can't be sure which function is called: a local of the same name or a name that
is defined twice. Types are also [worked out](type-variables.md) through calls. A `suggest` list is never reported.

At the REPL, `(check form)` gives the same findings as data, and `(infer expression)` gives the type that an expression
would give. Neither runs what you give it:

```lisp
(defn wait [(seconds :type Integer)] seconds)

(:message (first (check (wait "ten"))))
;=> "this is a String"
(:knowledge (infer (wait 1)))   ; worked out, as wait declares no :returns
;=> :known
```

## Types of the core library

The functions of the core library have types too, and `doc` shows them:

```lisp
(doc take)
;out> (take n coll)
;out> Types: n Number, coll (or (Seq A) nil). Returns (LazySeq A).
;out> Gives a lazy sequence of the first n items of coll, or all of them if there are fewer.
```

Your editor and `lispish check` judge a call of one as they judge yours, so `(take "two" [1 2])` is reported. These
types add no check as the program runs: each function checks its own arguments. Some names have no types yet, such as
special forms and macros. The types of the data frame and DuckDB libraries show in `doc`, `signature` and `infer`, and
`lispish check` does not yet judge calls of their functions.

The [list of types](type-names.md) has every name you can write, and how to bound one.
