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

Types are optional, and you can write one on any of the parameters of `defn`, `fn`, `defn-async` and `defmacro`. `def`
takes one too, as in `(def (port :type Int32) 8080)`, and checks the value it binds. A later `set!` isn't checked.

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
judge what is written out, such as `"ten"` or `:lihgt`, and names whose type you declared:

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
;out> Types: n Number, coll (or (Seq A) nil). Returns (Seq A).
;out> Gives a lazy sequence of the first n items of coll, or all of them if there are fewer.
```

Your editor and `lispish check` judge a call of one as they judge yours, so `(take "two" [1 2])` is reported. These
types add no check as the program runs: each function checks its own arguments. Some names have no types yet, such as
special forms and macros. The types of the data frame and DuckDB libraries show in `doc`, `signature` and `infer`, and
`lispish check` does not yet judge calls of their functions.

## Which types there are

| Written | Takes |
|---|---|
| `Integer`, `Number` | A whole number of any size, or a number of any kind |
| `Byte`, `Int16`, `Int32`, `Int64`, `Single`, `Double`, `Decimal` | A number that .NET would take as that type |
| `String`, `Char`, `Boolean`, `Keyword`, `Symbol`, `Function` | A value of that kind |
| `List`, `Vector`, `Set`, `Map`, `LazySeq`, `Array`, `Seq` | A collection. `(List Int32)` checks [the items](shapes.md) too |
| `{:street String}`, `(Tuple A B)`, `(fn [A] B)` | A [shape](shapes.md), a fixed list, or a function |
| `Pid`, `Ref`, `Atom`, `TRef`, `Agent`, `Chan` | A process's id, a reference, an atom, a tref, an agent or a channel |
| `Frame`, `GroupedFrame`, `Plan` | A [data frame](data-frames.md), its groups, or a lazy plan. See [column types](frames-types.md) |
| `Any`, `Object` | Anything, or anything but `nil` |
| `(one-of :a :b)`, `(suggest :a :b)` | [One of the values](value-sets.md), or any value with those offered |
| An enum, a record, a union, or a .NET type | A value of it |

`nil` only fits where the type says so, as `(or String nil)` does:

```lisp
(defn title [(name :type (or String nil))]
  (?? name "someone"))

(title nil)
;=> "someone"
```

Your own record, enum or imported type wins over a built-in type of the same name, and the editor and `check` warn you.
Write `lispish/List` to reach the built-in one. Two imports that give different types the same name are an error,
so give one of them another with `:as`.

C#'s `int`, `long`, `string` and `bool` work as types, and the editor offers to write `Int32`, `Int64`, `String` or
`Boolean` in their place.

## Bounds and tests

`Integer` and `Number` take `:min` and `:max`. `String`, `List`, `Vector`, `Set`, `Map`, `Array` and `Seq` take `:min-length` and
`:max-length`, and `String` also takes `:matches`. Each bound is written out as a value. For anything else, such as a limit that is worked out, `where` takes a type, a test and
a description. The description is what the error says was expected. A limit that you write often can have a name of its
own, with [defconstraint](constraints.md).

```lisp
(defn half [(n :type (where Integer (fn [x] (= 0 (mod x 2))) "an even number"))]
  (/ n 2))

(defn wait [(times :type (Integer :min 1))] times)

(wait 0)
;error> times must be (Integer :min 1)
```

## Optional and named parameters

The type goes last, after the default and the description. A default has to fit the type. A default of `nil`, or no
default, lets the parameter be `nil`.

```lisp
(defn split-on [(text :type String)
                &key (sep \, "what to split at" :type Char)]
  sep)
```

After `&`, the type is that of each argument. A [pattern](destructuring.md) takes a type too, as in
`({:keys [x y]} :type Map)`.

[Methods](generics.md) and [classes](classes.md) accept the same names, such as `Integer` and `String`. A method is
chosen by the kind of a value, so it takes `Integer` or `Int64` and not `Int32`. To ask what a
value is, call `(type-of value)`. `(types)` lists the types you can name, and `(types :record :union)` lists your
records and unions. `(types shop)` lists the types that a [module](modules.md) you've required exports.
