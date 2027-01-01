# Types for C# developers

You can write types on a Lispish function, and much of what you know from C# carries over. The main difference is that
types are optional, and a program isn't type-checked as a whole before it runs. [Types and type safety](types.md)
covers the type system.

## Signatures

A typed parameter is written `(name :type T)`, and `:returns T` says what the function returns. Names such as
`Int32` and `Decimal` are .NET's, and `Integer` is a whole number of any size.

```compare csharp
int Add(int a, int b) => a + b;

Add(2, 3);
---
(defn add [(a :type Int32) (b :type Int32)]
  :returns Integer
  (+ a b))
(add 2 3)
;=> 5
===
Add(2, "3");
---
(defn add [(a :type Int32) (b :type Int32)]
  (+ a b))
(add 2 "3")
;error> b must be Int32, but was given "3", a String
```

The result is an `Integer` because arithmetic doesn't keep to the range of an `Int32`.

Type variables go after the function's name, like a generic method's. `where-type` does the job of a `where` clause
for an interface.

```compare csharp
T Larger<T>(T a, T b)
    where T : IComparable<T>
    => a.CompareTo(b) > 0 ? a : b;

Larger(3, 9);
---
(defn larger<A> [(a :type A) (b :type A)] :returns A
  (declare (where-type A System.IComparable<A>))
  (if (> a b) a b))
(larger 3 9)
;=> 9
```

A variable doesn't make two arguments the same type: `A` covers whatever both are. See
[type variables](type-variables.md).

## When types are checked

C# checks types when you compile. A Lispish program runs without that step.

| When | What happens |
|---|---|
| In your editor | It underlines a value it can tell won't fit |
| `lispish check` | It reports the same problems without running the program |
| As the program runs | Each declared parameter and result is checked at every call |

Running a program doesn't check the whole of it first. A wrong call throws when it's reached, and one that's never
reached doesn't. Run [`lispish check`](tools.md) in your build to find wrong values ahead of time.


[`lispish publish`](publishing.md) checks the project first, and stops on an error.

A value of unknown type passes `lispish check`. *Strict mode* reports it, and is the closest thing to what you're used
to in C#. Turn it on for a file with `(language :types :strict)` at the top:

```lisp
(language :types :strict)

(defn twice [(n :type Integer)] :returns Integer
  (* n 2))

(twice 4)
;=> 8
```

For a whole [project](projects.md), add `(:language :types :strict)` to `project.lsp`. Strict mode changes what's
reported, not how the program runs. It still [misses some mistakes](strict-mode.md#what-it-doesnt-find), such as an
`(or String nil)` value passed to a `String` parameter.

## nil

`nil` is .NET's `null`. As with nullable reference types, a `String` doesn't take it and `(or String nil)` does. Unlike
in C#, where that's a compiler warning, a declared parameter refuses `nil` as the program runs.

```compare csharp
string Title(string? name)
    => name ?? "someone";

Title(null);
---
(defn title [(name :type (or String nil))]
  :returns String
  (?? name "someone"))
(title nil)
;=> "someone"
===
string Shout(string text)
    => text.ToUpper();

Shout(null);   // warning CS8625
---
(defn shout [(text :type String)]
  (.ToUpper text))
(shout nil)
;error> text must be String
```

## Records and shapes

`defrecord` is close to a C# `record`. The constructor checks typed fields, and `with` makes a changed copy.

```compare csharp
record Book(string Title, int Pages);

var book = new Book("Dune", 412);
var longer = book with { Pages = 420 };
---
(defrecord Book [(title :type String)
                 (pages :type Int32)])
(def book (Book "Dune" 412))
(:pages (with book :pages 420))
;=> 420
```

A *shape* has no C# equivalent. It types the keys of a dictionary, so you can check plain data without making a class
for it.

`deftype` gives it a name. See [shapes](shapes.md).

```lisp
(deftype Address {:city String :zip (Optional String)})

(defn city [(a :type Address)] :returns String
  (:city a))

(city {:city "Leeds"})
;=> "Leeds"
(city {:town "Leeds"})
;error> a has no key :town
```

## Unions

A [union](unions.md) is a fixed set of cases, like a closed set of records. A `match` has to cover every case. In C#,
a `switch` over an ordinary record hierarchy needs a `_` arm, so a new record goes unnoticed. C# 15's `closed` and
`union` types close that gap, and Lispish can declare [both](closed-classes.md) [kinds](union-types.md) for .NET.

```compare csharp
abstract record Payment;
record Paid(decimal Amount) : Payment;
record Refused(string Reason) : Payment;

string Describe(Payment p) => p switch
{
    Paid x => $"paid {x.Amount}",
    Refused x => x.Reason,
    _ => throw new InvalidOperationException()
};
---
(defunion Payment
  (Paid (amount :type Decimal))
  (Refused (reason :type String)))

(defn describe [(p :type Payment)]
  (match p
    (Paid amount) (str "paid " amount)
    (Refused reason) reason))

(describe (Paid 5M))
;=> "paid 5"
```

A missing case is an error with or without strict mode. It's reported by `lispish check`, or when the program first
reaches the `match`.

For "one of these types", with no wrapping, write a [choice](choices.md) such as `(or Int64 String)`.

Next, the [types tutorial](types-tutorial.md) takes a program from no types to strict mode.
