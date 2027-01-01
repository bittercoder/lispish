# Types you can write

Use this page to find the name of a type to write after `:type` or `:returns`. It also shows how to limit which values a
type accepts. [Types on parameters](typed-parameters.md) explains where types go.

## Which types there are

| Written | Accepts |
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
