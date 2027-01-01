# Types on parameters

A function that greets someone by name makes no sense if it's given the number 42. Write `(name :type T)` to make a
parameter accept only values of the type `T`. A wrong value causes an error at the call. The error underlines the
argument and shows the declaration.

```lisp
(defn greet [(name :type String)]
  (str "Hello " name))

(greet "Ada")
;=> "Hello Ada"
(greet 42)
;error> name must be String, but was given 42, an Integer
```

[Types](types.md) are optional. You can add one to any parameter of `defn`, `fn`, `defn-async` or `defmacro`.

`def` accepts a type too, as in `(def (port :type Int32) 8080)`. The value is checked, and so is any value that you later
assign with `set!`.

## What a function returns

Write `:returns` and a type after the parameters to say what a function returns. You can use it with `defn`, `fn`,
`defn-async` and `defmacro`. The result is checked on every call:

```lisp
(defn total [(prices :type (List Int32))] :returns Int32
  (reduce + 0 prices))

(total (list 2 3))
;=> 5
```

For `defn-async`, the type describes what `await` returns. For a macro, it describes what a call of the macro
returns.

Your editor can write `:returns` for you with the "Add :returns" action. It's offered when the function's last
expression is a literal, or calls a function in the file that declares its return type.

## Known and unknown

In your editor, the help shown while you type a call says what a function returns, and how much is known about it.
`doc` shows a return type only when it's known.

| The editor shows | Meaning |
| --- | --- |
| `Returns Int32.` | The type is declared. Using the result wrongly is reported before running. |
| `Returns (where ...), checked when it runs.` | The type has a `where` test, which only running can answer. |
| `Returns: unknown until it runs, ...` | Nothing declares it. |

To find what's still missing a type, call `(unknowns)`. It lists your own definitions, and `(unknowns my.module)` lists
those of a loaded module. Each entry says what to write. The ones that Lispish can work out come first:

```lisp
(defn answer [] 42)

(:fix (first (unknowns)))
;=> "Write :returns Integer after its parameters."
```

## .NET and nil

.NET libraries can mark which parameters and properties accept `null`. Lispish follows these marks, so
`(new System.Uri nil)` causes an error at the call. Some libraries have no marks, and then `nil` is accepted.

## Before it runs

Your editor and [`lispish check`](tools.md) can report a wrong value without running the program. They can check:

- a value written in the code, such as `"ten"` or `:lihgt`
- a name whose type you declared
- a value whose type they can work out, such as each item of `[1 (name)]` where `name` returns a `String`

```lisp no-run
(defn wait [(seconds :type Integer)] seconds)

(wait "ten")   ; error: this is a String
```

Nothing is reported when it isn't certain which function is called. This happens if a local variable has the same name
as the function, or the name is defined twice. A [`suggest` list](value-sets.md) is never reported.

At the REPL, `(check form)` returns the same reports as data. `(infer expression)` returns the type that an expression
would have. Neither one runs your code:

```lisp
(defn wait [(seconds :type Integer)] seconds)

(:message (first (check (wait "ten"))))
;=> "this is a String"
(:knowledge (infer (wait 1)))   ; worked out, as wait declares no :returns
;=> :known
```

## Types of the core library

The built-in functions have types too, and `doc` shows them:

```lisp
(doc take)
;out> (take n coll)
;out> Types: n Number, coll (or (Seq A) nil). Returns (LazySeq A).
;out> Gives a lazy sequence of the first n items of coll, or all of them if there are fewer.
```

Your editor and `lispish check` use these types, so `(take "two" [1 2])` is reported. The types add no check while the
program runs, because each function checks its own arguments.

Some names have no types yet, such as special forms and built-in macros. The data frame and DuckDB libraries show their types in `doc`,
`signature` and `infer`. `lispish check` doesn't yet check calls of their functions.

The [list of types](type-names.md) has every name you can write.
