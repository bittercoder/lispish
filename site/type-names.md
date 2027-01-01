# Types you can write

A type is written after `:type` or `:returns`. This page lists the ones that Lispish knows, and how to narrow one. See
[types on parameters](typed-parameters.md) for where they go.

## Which types there are

| Written | Takes |
|---|---|
| `Integer`, `Number` | A whole number of any size, or a number of any kind |
| `Byte`, `Int16`, `Int32`, `Int64`, `Single`, `Double`, `Decimal` | A number that .NET would take as that type |
| `BigInteger`, `Ratio` | A large whole number, or a fraction |
| `String`, `Char`, `Boolean`, `Keyword`, `Symbol`, `Function` | A value of that kind |
| `DateTime`, `Guid` | A .NET date and time, or GUID |
| `nil`, `Nothing` | `nil`, or no value at all, as a function that always throws returns |
| `List`, `Vector`, `Set`, `Map`, `LazySeq`, `Array`, `Seq` | A collection. `(List Int32)` checks [the items](shapes.md) too |
| `{:street String}`, `(Tuple A B)`, `(fn [A] B)` | A [shape](shapes.md), a fixed list, or a function |
| `Pid`, `Ref`, `Atom`, `TRef`, `Agent`, `Chan` | A process's id, a reference, an atom, a tref, an agent or a channel |
| `(Atom T)`, `(TRef T)` | An atom or a tref that [holds a `T`](#atoms-trefs-and-tasks) |
| `Task`, `(Task T)` | A .NET task, and one whose result is a `T` |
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

## Atoms, trefs and tasks

`(Atom T)` and `(TRef T)` say what an atom or a [tref](transactions.md) holds, so `check` knows what `deref` returns.

```lisp
(def (total :type (Atom Integer)) (atom 0))

(defn next-total [] :returns Integer
  (+ @total 1))

(next-total)
;=> 1
```

When the program runs, the value held at that moment is checked. A later `reset!` or `swap!` isn't checked at run time.
`check` reports one that writes another type.

`(Task T)` is a task with a result of type `T`, which is the type `await` gives you. The result isn't checked at run
time, because the task may not have finished.

```lisp
(defn-async twice [(work :type (Task Integer))] :returns Integer
  (* 2 (await work)))
```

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
[Asking about types](asking-about-types.md) has the rest.
