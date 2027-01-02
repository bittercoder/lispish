# Types and conversions

You can give .NET types short names, and Lispish converts your values to the types that .NET methods take.

## Generic types

Type arguments go in angle brackets, with no spaces. An indexer is called `.Item`. You can write C#'s names, such as
`string`, `int` and `long`, wherever a type is named.

```lisp
(def ages (new System.Collections.Generic.Dictionary<string,int>))
(set! (.Item ages "Ada") 36)
(.Item ages "Ada")
;=> 36
```

The key and value types of a `Dictionary` or a `ConcurrentDictionary` are part of its type. So `lispish check` reports `(.Add ages "Alan" "41")`,
because `"41"` isn't an `int`.

A generic method takes type arguments the same way. Usually you can leave them out, because they're worked out from
the arguments.

```lisp
(.Length (System.Array:Empty<string>))
;=> 0
```

## import

`import` gives types short names, so you don't have to write full names. Import one type by its full name, several from
a namespace in a list, or pick a name with `:as`. The `<>` or `<,>` of a generic type can be left off.

```lisp
(import (System.Collections.Generic List HashSet))
(import System.Text.StringBuilder :as Builder)
(import System.Collections.Generic.Dictionary<,>)

(.Count (new Dictionary<string,int>))
;=> 0
(.Count (new HashSet<int> (list 1 1 2)))
;=> 2
(.ToString (new Builder "hi"))
;=> "hi"
```

Importing a namespace on its own, as in `(import System.Text.Json)`, adds its
[extension methods](#collections-and-extension-methods). It doesn't give its types short names: import the types you
want, as above.

## cast and as

A whole number is a `System.Int64`, `1.5` is a `System.Double` and `1.5M` is a `System.Decimal`. See
[Numbers](numbers.md). Lispish converts a number to the type a method takes when the value fits. It doesn't convert
a double or a decimal to a whole number, or a decimal to a double.

A keyword names a member of an enum: `:Monday` is `DayOfWeek.Monday`. Case and hyphens don't matter, so `:monday` is
accepted, and so is `:local-application-data` for `SpecialFolder.LocalApplicationData`. An enum's value prints as
.NET's name for it, and a `[Flags]` enum takes a set of them; see [sets of values](value-sets.md). As in C#, a type's implicit conversion operators
are used, so a `DateTime` can be passed where a `DateTimeOffset` is wanted.

```lisp
(.GetDayName (.DateTimeFormat System.Globalization.CultureInfo:InvariantCulture) :monday)
;=> "Monday"
```

`(cast Type value)` converts a value yourself. A cast that can't be done is an error.

```lisp
(cast int 3.7)
;=> 3
(cast char 65)
;=> \A
(cast int "three")
;error> cannot cast "three" to System.Int32
```

`(as Type value)` never changes a value. It returns `nil` if the value can't be passed as that type.

```lisp
(as string "a")
;=> "a"
(as string 5)
;=> nil
```

Both take `String`, `Boolean`, `Double` and other names that a [type annotation](types.md) uses for one .NET type.
`Integer` isn't one, as its values are `long` or `BigInteger`.

Both also choose between overloads. A `cast` to a number type gives a [sized integer](numbers.md#sized-integers),
which keeps choosing after you store it in a variable:

```lisp
(.Length (System.BitConverter:GetBytes (cast int 1)))   ; GetBytes(int)
;=> 4
(def one (cast int 1))
(.Length (System.BitConverter:GetBytes one))            ; GetBytes(int) too
;=> 4
(.Length (System.BitConverter:GetBytes 1))              ; GetBytes(long)
;=> 8
```

For any other type, the choice is made only where `cast` or `as` is written in the argument itself.

## Collections and extension methods

You can pass a list, set or map where .NET wants a collection that it can only read, such as `IEnumerable<T>`,
`IReadOnlyList<T>`, `IReadOnlyDictionary<K,V>` or an array. A method that takes a collection it can write to, such as
a `List<T>` or an `IDictionary<K,V>`, would change a copy, so you make the copy yourself with `new`, `mutable-set` or
`mutable-dict`. Functions such as `map`, `filter` and `first` work on .NET collections.

```lisp
(import (System.Collections.Generic List))
(def numbers (new List<int> (list 3 1 2)))
(.Sort numbers)
(map identity numbers)
;=> (1 2 3)
(System.String:Join "-" numbers)
;=> "1-2-3"
```

`.Name` also calls the extension methods of `System.Linq`. A lazy result from .NET prints as an object, so turn it
into a list to see it.

```lisp
(.Sum (list 1 2 3))
;=> 6
(apply list (.Where (list 1 2 3) (fn [x] (> x 1))))
;=> (2 3)
```

For the extension methods of another namespace, import it first:

```lisp
(import System.Text.Json)
(def json (System.Text.Json.JsonDocument:Parse "[1, 2]"))
(.Length (.Deserialize<System.Int32[]> (.RootElement json)))
;=> 2
```

## Lispish types on .NET types

A .NET class can't say everything that a Lispish type does. For a record field of type `(Integer :min 1)`, .NET sees a
`long`. The class that Lispish makes for a record or a union carries the rest in a `LispishType` attribute, from the
`Lispish.Abstractions` package. Another program that embeds Lispish can read the declaration from the class.

C# code can apply the attribute too. The first argument is the version, which is 1. The second is the declaration,
written as data. `typeof` arguments after it are the .NET types that the data refers to.

```csharp
[LispishType(1, """(record "shop" "Price" ("amount" (Integer :min 0)))""")]
public sealed record Price(long Amount);
```

On a C# method or constructor, the attribute also goes on a parameter or on the return value. Lispish checks each
argument and the result against it when the member is called, and `lispish check` and editors report what they can tell
before the program runs.

```csharp
public static long Twice([LispishType(1, "(Integer :min 1)")] long n) => n * 2;

[return: LispishType(1, "(Integer :min 1)")]
public static long NextId() => 1;
```

```text
(Shop.Numbers:Twice 0)   ; error: n must be (Integer :min 1)
```

The result of a method that returns a task isn't checked, nor are the values left in `out` and `ref` parameters. A
sequence that isn't a collection isn't run to check its items.

Lispish reads the attribute and never runs it. A test written with `where` isn't run for a type read this way. If the
version is one that Lispish doesn't know, or the data is broken, Lispish warns once and uses the .NET type.
