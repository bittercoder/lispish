# Types and type safety

Suppose a function doubles a number, and somewhere your program passes it the text `"4"`. You want to hear about that at
the call, not from a line deep inside the function. Types let you say what a value should be, so that Lispish can report
the mistake.

A **type** is a kind of value, such as a string or a whole number. **Type safety** means that a value of the wrong kind
is caught and reported.

Every value in Lispish has a type, whether or not you write one in your code. Adding a number to a string is an error:

```lisp
(type-of 42)
;=> Integer
(type-of "42")
;=> String
(+ 1 "42")
;error> +: expected a Number
```

## Writing types down

You don't have to write types in your code. Without them, a wrong value causes an error only when something can't use
it. Here `double` is given the string `"4"`. Nothing complains at the call. The error comes from `*`, inside the
function:

```lisp
(language :types :loose)   ; strict mode would ask what n takes
(defn double [n] (* 2 n))

(double "4")
;error> The * function expects arguments of this type
```

Write `(name :type T)` to say what a parameter takes. Write `:returns T` to say what the function returns. A wrong
value is then reported at the call, which is usually closer to the mistake.

```lisp
(defn double [(n :type Integer)] :returns Integer
  (* 2 n))

(double "4")   ; the same call, now with a type on n
;error> n must be Integer, but was given "4", a String
```

## When types are checked

| When | What is checked |
| --- | --- |
| As you write | Your editor reports values it can tell won't fit |
| Before running, if you ask | [`lispish check`](typed-parameters.md#before-it-runs) reports the same kind of problem |
| As the program runs | Each declared parameter and result, at every call |
| In [strict mode](strict-mode.md), which is on by default | The editor and `lispish check` also report types they can't work out |

Running a program doesn't check the whole of it first. A wrong call fails when the program reaches it, and one that is
never reached doesn't fail. The editor and `lispish check` can find it, but they can't find every mistake. A value read
from a file, for example, is only known when the program runs.

## Your own types

You can make types for the things in your program, such as a drink or an order.

- [`deftype`](shapes.md) gives a name to a type, such as a dictionary with certain keys.
- [`defrecord`](records.md) makes a new kind of value with named fields.
- [`defenum`](value-sets.md) lists the only values that are allowed.

Then use the name after `:type` or `:returns`:

```lisp
(defenum Size :small :large)

(defrecord drink [(name :type String) (size :type Size)])

(defn label [(d :type drink)] :returns String
  (str (:name d) ", " (:size d)))

(label (drink "tea" :large))
;=> "tea, :large"
(label {:name "tea" :size :large})
;error> d must be drink
```

Other pages cover [distinct types](shapes.md#distinct-types), such as a `Meters` that you can't mix up with a plain
number. A [protocol](protocols.md#protocols-as-types)'s name is also a type. `(and A B)` requires a value to be
[both of two types](shapes.md#both-of-two-types).

`Integer` allows 0 and -2, but you can't order 0 cups. Add a [constraint](constraints.md) to rule them out.
`(Integer :min 1)` is a whole number that is 1 or more:

```lisp
(defn order [(cups :type (Integer :min 1))]
  cups)

(order 0)
;error> cups must be (Integer :min 1)
```

## One of several

Some values can be one of several things. For example, a payment is either paid, with an amount, or refused, with a
reason. A [union](unions.md) names each case and the data it holds. A `match` on a union has to cover every case.

If you only need to accept two types, such as a number or a string, use a [choice](choices.md): `(or Int64 String)`.

```lisp
(defunion Payment (paid amount) (refused reason))

(defn describe [p]
  (match p
    (paid amount) (str "paid " amount)))

(describe (paid 5))
;error> match: not exhaustive, missing refused
```

After a test such as `(string? x)`, Lispish [knows that `x` is a string](choices.md#narrowing) in the code that runs
when the test passes.

## Types and .NET

Lispish values are .NET objects. A string is a `System.String`, and a whole number that's small
enough is a `System.Int64`. A record is a .NET class and `defenum` makes a .NET enum. You can use
[.NET types](dotnet-types.md) in a signature too.

`Integer` is a whole number of any size. You can also use .NET's names, such as `Int32`, which accept only numbers in
that type's range. The value gets that [size](numbers.md#sized-integers), and .NET still sees a `long`:

```lisp
(defn seats [(n :type Int32)]
  (str (.GetType n)))

(seats 4)
;=> "System.Int64"
(seats 9999999999)
;error> n must be Int32
```

In C#, you can pass `3` where a `double` is expected. Lispish does the same. A function with a `Double` parameter gets
`3.0`, so its arithmetic is never integer arithmetic:

```lisp
(defn average [(total :type Double) (count :type Double)]
  (/ total count))

(average 1 4)
;=> 0.25
```

This is an *implicit conversion*. It happens when you pass an argument, fill a record field or return a result, and the
value doesn't fit the declared type. `Decimal` and `Single` parameters take whole numbers this way too.

Some whole numbers are too large for a `Double` to hold exactly. Lispish doesn't round them for you:

```lisp
(defn half [(n :type Double)]
  (/ n 2.0))

(half 9007199254740993)
;error> 9007199254740993 has no exact Double
```

A `def` with a type, `set!`, [`expect` and `matches?`](checking-values.md) don't convert. Neither do the items of a list
or another collection.

### Converting your own types

`defconversion` says how to make one type from another. It looks like `fn` with one typed parameter and `:returns`:

```lisp
(defrecord Celsius [(degrees :type Double)])
(defrecord Fahrenheit [(degrees :type Double)])

(defconversion [(c :type Celsius)] :returns Fahrenheit
  (Fahrenheit (+ 32.0 (* 1.8 (:degrees c)))))

(defn forecast [(t :type Fahrenheit)]
  (:degrees t))

(forecast (Celsius 20.0))
;=> 68.0

(:degrees (cast Fahrenheit (Celsius 0.0)))
;=> 32.0
```

A conversion like this one is implicit. It has to be [pure](effects.md), because nothing at the call shows that it runs.
Write `(defconversion :explicit ...)` for a conversion that prints, can fail or loses something. Only `cast` and
`:accepts` use that one. What it does counts as an [effect](effects.md) of the function that uses it:

```lisp
(defrecord Money [(cents :type Integer)])

(defconversion :explicit [(n :type Integer)] :returns Money
  (Money n))

(defn price [(m :type Money)] (:cents m))

(price (cast Money 250))
;=> 250

(price (expect Any 250))
;error> price: m must be Money
```

A conversion has no name. Its two types identify it, so there is only one for each pair. If you change it at the REPL, the new one replaces it. Write it in the module that
defines one of the two types. Lispish uses one conversion at a time, and never chains two.

The two types are records, unions, classes or built-in types. Methods of .NET types don't use `defconversion`.

### Taking no conversions

Write `:strict true` after a parameter's type to turn conversion off. The caller then has to pass a value of the type:

```lisp
(defn area [(width :type Double :strict true) (height :type Double :strict true)]
  (* width height))

(area 2.0 3.0)
;=> 6.0

(area 2 3.0)
;error> 2 is an Integer, which width does not convert
```

`:filter` says which arguments a parameter takes. It names the ways that an argument can arrive:

| Way | The argument is |
|---|---|
| `:exact` | of the declared type itself |
| `:derived` | of a type that derives from it, or implements it |
| `:converted` | of another type, and is converted |

A parameter takes all three unless you say otherwise. Write one way, or a vector of them. `:strict true` is short for
`:filter [:exact :derived]`. This function takes streams of any kind except a plain `MemoryStream`:

```lisp
(defn describe [(s :type System.IO.MemoryStream :filter :derived)]
  "a stream of my own")

(describe (new System.IO.MemoryStream))
;error> takes only what derives from it
```

`:rejects` names types that a parameter doesn't take. Write one type, or a vector of them:

```lisp
(defn scale [(factor :type Number :rejects [Integer Decimal])]
  (* factor 2.0))

(scale 1.5)
;=> 3.0

(scale 3)
;error> 3 is an Integer, which factor does not take
```

For any other rule, give `:filter` a function. It gets the name of the argument's type and the way it arrived, and
returns a truthy value to let the argument in:

```lisp
(defn no-whole-numbers [given way]
  (not= given 'Integer))

(defn volume [(litres :type Double :filter no-whole-numbers)]
  litres)

(volume 2)
;error> 2 is an Integer, which litres does not take
```

A filter function has to be [pure](effects.md). `lispish check` doesn't run it, so it reports what the function refuses
only as the program runs.

Write only one of `:strict`, `:filter` and `:rejects` on a parameter.

### Adding a conversion

`:accepts` lets a parameter take a type that has no implicit conversion. Give it the type and a function that converts:

```lisp
(defn wait [(seconds :type Double
                     :accepts (:type String :converter (fn [s] (System.Double:Parse s))))]
  seconds)

(wait "2.5")
;=> 2.5
```

Give a vector to list several, as in `:accepts [(:type String :converter f) (:type Boolean :converter g)]`. A type that
`:accepts` lists gets in even if `:strict` or `:filter` would refuse it. The converter's result has to fit the declared
type, and isn't converted again.

A converter can't print, change anything or read anything that can change. `lispish check` doesn't run it.

Write a type alone to use a conversion that is there already. It takes an `:explicit` `defconversion` or a .NET
conversion operator, which has to exist when the function is defined:

```lisp
(defrecord Id [(value :type Integer)])
(defconversion :explicit [(n :type Integer)] :returns Id (Id n))

(defn find-user [(id :type Id :accepts Integer)]
  (:value id))

(find-user 7)
;=> 7
```

`:strict`, `:filter`, `:rejects` and `:accepts` work on a record's field too.

The editor shows `→ Double` after a value that you write out and that is converted. Completion offers an `Integer` where a
`Double` is wanted. The doc of a function with a docstring says what its `Double` and `Decimal` parameters, and those
with `:accepts`, also take. `lispish check` reports an argument that they refuse, where it can tell before the
program runs. A keyword that names an enum member counts as converted.

A .NET type in a signature works the same way. It accepts a value of that type, or of a type that derives from it or
implements it. It also accepts a value that .NET converts to it implicitly, as a `DateTime` converts to a
`DateTimeOffset`:

```lisp
(defn year [(when :type System.DateTimeOffset)]
  when.Year)

(year (new System.DateTime 2027 1 1))
;=> 2027
```

A value with no implicit conversion is an error:

```lisp
(defn year [(when :type System.DateTimeOffset)]
  when.Year)

(year "2027-01-01")
;error> when must be System.DateTimeOffset
```

A few values are written differently in Lispish, so these also fit:

| Declared type | Also accepts |
|---|---|
| A sized integer, such as `System.Int32` | A whole number in its range |
| An enum | A keyword that names a member, such as `:monday` for `System.DayOfWeek` |
| A delegate, such as `System.Func<Int32,Int32>` | A function it can call |
| A read-only collection interface, such as `IReadOnlyList<Int32>` | A collection whose items fit |

An array type such as `System.Int32[]` accepts only an array, so a vector doesn't fit it.

A [type pattern](pattern-matching.md) in `match` takes the same values. `(Int32 n)` takes `5`.

`nil` is .NET's `null`. A parameter of type `String` doesn't accept it. Write `(or String nil)` to allow it. This is
like `string?` in C#, except that Lispish also checks it as the program runs.

You can also write it as C# does. `Int32?` means the same as `(or Int32 nil)`, and so does `Nullable<Int32>`:

```lisp
(defn label [(seat :type Int32?)]
  (if (nil? seat) "standing" (str "seat " seat)))

(list (label nil) (label 12))
;=> ("standing" "seat 12")
```

The `?` goes on the whole type or on an item of a Lispish type, as in `(List Int32?)`. It can't go inside a .NET name
such as `List<Int32?>`.

Class members take the same spellings. A member that returns `Int32?` can give `nil`, which one that returns `Int32`
can't.

Some details of a Lispish type, such as a constraint, have no equivalent in a .NET class. Lispish stores them on the class as [metadata](dotnet-types.md#lispish-types-on-net-types).

Next, the [types tutorial](types-tutorial.md) takes a program from no types to strict mode.
