# Types you can write

Use this page to find the name of a type to write after `:type` or `:returns`. It also shows how to limit which values a
type accepts. [Types on parameters](typed-parameters.md) explains where types go.

## Which types there are

| Written | Accepts |
|---|---|
| `Integer`, `Number` | A whole number of any size, or a number of any kind |
| `Byte`, `Int16`, `Int32`, `Int64` | A whole number in that type's range |
| `Double`, `Single`, `Decimal` | Only [a number of that type](types.md#types-and-net), so `1.0` but not `1` |
| `BigInteger`, `Ratio` | A large whole number, or a fraction |
| `String`, `Char`, `Boolean`, `Keyword`, `Symbol`, `Function` | A value of that kind |
| `DateTime`, `Guid` | A .NET date and time, or GUID |
| `nil`, `Nothing` | `nil`, or no value at all, as a function that always throws returns |
| `List`, `Vector`, `Set`, `Map`, `LazySeq`, `Array`, `Seq` | A collection. `(List Int32)` checks [the items](shapes.md) too |
| `{:street String}`, `(Tuple A B)`, `(fn [A] B)` | A [shape](shapes.md), a fixed list, or a function |
| `Pid`, `Ref`, `Atom`, `TRef`, `Agent`, `Chan` | A process's id, a reference, an atom, a tref, an agent or a channel |
| `MutableDictionary`, `(MutableDictionary K V)` | A .NET dictionary that can change, and one with [keys of `K` and values of `V`](collections.md#declaring-the-types-of-a-dictionary) |
| `(Pid name)` | The id of a process that runs [the server](servers.md#typed-replies) `name` |
| `(Atom T)`, `(TRef T)` | An atom or a tref that [holds a `T`](#atoms-trefs-and-tasks) |
| `stm/Queue`, `(stm/Queue T)` | A queue of `lispish.stm`, and one that [only holds a `T`](transaction-queues.md#typed-queues) |
| `Task`, `(Task T)` | A .NET task, and one whose result is a `T` |
| `Frame`, `GroupedFrame`, `Plan` | A [data frame](data-frames.md), its groups, or a lazy plan. See [column types](frames-types.md) |
| `Any`, `Object` | Anything, or anything but `nil` |
| `(one-of :a :b)`, `(suggest :a :b)` | [One of the values](value-sets.md), or any value with those offered |
| An enum, a record, a union, or a .NET type | A value of it |

A type accepts `nil` only if it says so, as `(or String nil)` does:

```lisp
(defn title [(name :type (or String nil))]
  (?? name "someone"))

(title nil)
;=> "someone"
```

You might give your own record, enum or imported type the same name as a built-in type. Then the name means your type,
and your editor and `lispish check` warn you. Write `lispish/List` to get the built-in one.

If two imports bring in different types with the same name, that's an error. Rename one of them with `:as`.

C#'s `int`, `long`, `string` and `bool` work as types, and the editor offers to write `Int32`, `Int64`, `String` or
`Boolean` in their place.

## Atoms, trefs and tasks

An atom holds a value that can change. Declaring a parameter as `Atom` doesn't say what's inside, so `lispish check`
doesn't know what you get when you read it. Write `(Atom T)` to say that it holds a `T`. `(TRef T)` does the same for a
[tref](transactions.md). `lispish check` then knows the type that `deref` returns, written `@` for short:

```lisp
(def (total :type (Atom Integer)) (atom 0))

(defn next-total [] :returns Integer
  (+ @total 1))

(next-total)
;=> 1
```

An atom keeps the type that you first declare for it. Here that happens when you pass the atom to `bump`. Every
`reset!` and `swap!` is checked from then on, even through a parameter declared only `Atom`:

```lisp
(defn bump [(a :type (Atom Integer))] :returns Any (swap! a inc))
(defn clear [(a :type Atom)] :returns Any (reset! a "none"))

(def hits (atom 0))
(bump hits)
;=> 1
(clear hits)
;error> reset!: this atom holds Integer, but was given "none", a String
```

The type has to match exactly. An atom that keeps `Integer` can't be passed as an `(Atom Number)`. A parameter declared
`Atom` or `(Atom Any)` takes any atom, and doesn't give it a type. Neither does `matches?`.

A [mutable dictionary](collections.md#declaring-the-types-of-a-dictionary) keeps the types of its keys and values in the
same way.

A [tref](transactions.md) keeps its type in the same way, and `(TRef Any)` takes any tref. Inside `dosync`, the tref gets
the type when the transaction commits. The transaction's own writes are checked before that.

`(Task T)` is a .NET task whose result is a `T`, so `await` returns a `T`. The result isn't checked when the program
runs, because the task may not have finished.

```lisp
(defn-async twice [(work :type (Task Integer))] :returns Integer
  (* 2 (await work)))
```

## Constraints and tests

A [constraint](constraints.md) such as `(Integer :min 1)` limits a type. The constraints page lists the built-in ones,
and shows how to define your own with `defconstraint`.

For a one-off test, use `where`. It takes a type, a test function and a description. The error uses the description to
say what was expected:

```lisp
(defn half [(n :type (where Integer (fn [x] (= 0 (mod x 2))) "an even number"))]
  (/ n 2))

(half 3)
;error> half expects n to be
```

## Optional and named parameters

An optional or named parameter can have a default value and a description. Write the type after them. The default has
to fit the type. If the default is `nil`, or there's no default, the parameter can also be `nil`, even though its type doesn't say so.

```lisp
(defn split-on [(text :type String)
                &key (sep \, "what to split at" :type Char)]
  sep)
```

For a rest parameter, written after `&`, the type applies to each argument. A [destructuring pattern](destructuring.md)
can have a type too, as in `({:keys [x y]} :type Map)`.

[Methods](generics.md) and [classes](classes.md) use the same names, such as `Integer` and `String`. Lispish chooses a
method by the value's type. That means you can write `Integer` or `Int64` for a method, but not `Int32`.

To find a value's type, call `(type-of value)`. `(types)` lists the types you can name, and `(types :record :union)` lists your records and unions. `(types shop)` lists
the types that the [module](modules.md) `shop` exports, once you've required it.
[Asking about types](asking-about-types.md) has more.
