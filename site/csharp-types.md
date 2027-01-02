# Types for C# developers

You're used to the compiler catching a string passed where a number belongs. In Lispish you can get the same kind of
report by writing types on your functions, and much of what you know from C# carries over. The main difference is that
types are optional, and a program isn't type-checked as a whole before it runs. [Types and type safety](types.md)
covers the type system.

## Signatures

Write a typed parameter as `(name :type T)`, where `T` is the type. To declare the return type, write `:returns T` after
the parameters. You can use .NET's type names, such as `Int32` and `Decimal`. `Integer` is a whole number of any size.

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

Adding two `Int32` values gives an `Int32`. A sum that doesn't fit is an error, where C# wraps round by default. The
first `add` declares its result as `Integer`, which accepts any whole number. That doesn't change the sum, which is
still an `Int32`. [Sized integers](numbers.md#sized-integers) has the rules.

Lispish has type variables, which are like C#'s generic type parameters. Write them after the function's name. To require
an interface, as a `where` clause does, use `where-type`:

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

Unlike C#, using `A` twice doesn't require both arguments to have the same type. If they differ, `A` stands for either
of them. See [type variables](type-variables.md).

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

*Strict mode* is on by default. `lispish check` and your editor report a value whose type they can't work out, which
is close to what you're used to in C#:

```lisp
(defn twice [(n :type Integer)] :returns Integer
  (* n 2))

(twice 4)
;=> 8
```

Strict mode only changes what's reported, so your program runs the same way. To turn it off, write
`(language :types :loose)` at the top of a file. Strict mode still
[misses some mistakes](strict-mode-limits.md), such as a misspelled key of a dictionary.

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

`:title` and `:pages` come from the fields `title` and `pages`. `(:pages book)` reads a field, and
`(with book :pages 420)` copies the record with `:pages` changed.

C# has no equivalent of a *shape*. A shape is a type for a dictionary: it says which keys the dictionary has, and the
type of each value. With one, you can check plain data without making a class for it.

Use `deftype` to give a shape a name. Below, `:city` is a key and `String` is the type of its value.
`(Optional String)` means that the dictionary can leave out `:zip`. See [shapes](shapes.md).

```lisp
(deftype Address {:city String :zip (Optional String)})

(defn city [(a :type Address)] :returns String
  (:city a))

(city {:city "Leeds"})
;=> "Leeds"
(city {:town "Leeds"})
;error> the type of a does not allow the key :town
```

## Unions

In C#, a `switch` over an ordinary record hierarchy needs a `_` arm. If you add a record, nothing tells you which
`switch` expressions don't handle it. A Lispish [union](unions.md) is a fixed set of cases, and a `match` has to cover
every one.

C# 15's `closed` and `union` types solve the same problem. If C# code has to use your type, Lispish can also declare
[closed classes](closed-classes.md) and [unions of .NET types](union-types.md).

In `defunion`, each case has a name and typed fields. In `match`, `(Paid amount)` matches a `Paid` and names its field
`amount`. The `M` in `5M` makes a decimal, as in C#.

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

A missing case is an error with or without strict mode. `lispish check` reports it. If you don't run the check, you see
it when the program first reaches the `match`.

If you only need to accept one of several types, without named cases, write a [choice](choices.md) such as
`(or Int64 String)`.

Next, the [types tutorial](types-tutorial.md) takes a program from no types to strict mode.
