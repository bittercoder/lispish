# Types and type safety

A **type** is a kind of value, such as a string or a whole number. **Type safety** means that a value of the wrong kind
is caught and reported, so that it isn't used as something it's not.

Every value in Lispish has a type, whether or not you write one in your code. Adding a number to a string is an error:

```lisp
(type-of 42)
;=> Integer
(type-of "42")
;=> String
(+ 1 "42")
;error> The + function expects arguments of this type
```

## Writing types down

Types in your own code are optional. A function without them runs, and a wrong value fails only where something inside
can't use it. Here the error would be at `*`, inside the function:

```lisp
(defn double [n] (* 2 n))

(double 4)
;=> 8
```

Write `(name :type T)` to say what a parameter takes, and `:returns T` to say what the function returns. A wrong value
is then reported at the call, which is usually closer to the mistake.

```lisp
(defn double [(n :type Integer)] :returns Integer
  (* 2 n))

(double "4")
;error> n must be Integer, but was given "4", a String
```

## When types are checked

| When | What is checked |
| --- | --- |
| As you write | Your editor reports values it can tell won't fit |
| Before running, if you ask | [`lispish check`](typed-parameters.md#before-it-runs) reports the same kind of problem |
| As the program runs | Each declared parameter and result, at every call |
| In [strict mode](strict-mode.md) | The editor and `lispish check` also report types they can't tell |

Running a program doesn't check the whole of it first. A wrong call fails when the program reaches it, and one that is
never reached doesn't fail. The editor and `lispish check` can find it, but they can't find every mistake. A value read
from a file, for example, is only known when the program runs.

## Your own types

You can name the types that your program is about. [`deftype`](shapes.md) names the keys of a dictionary,
[`defrecord`](records.md) makes a new kind of value, and [`defenum`](value-sets.md) lists the values that are allowed.
Then use the name in a function's signature, which is its parameters and result:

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

A type can also be narrowed. `(Integer :min 1)` is a whole number that is 1 or more:

```lisp
(defn order [(cups :type (Integer :min 1))]
  cups)

(order 0)
;error> cups must be (Integer :min 1)
```

## Types and .NET

Lispish runs on .NET, and its values are .NET objects. A string is a `System.String`, and a whole number that's small
enough is a `System.Int64`. A record is a .NET class and `defenum` makes a .NET enum. You can use
[.NET types](dotnet-types.md) in a signature too.

`Integer` is a whole number of any size. .NET's narrower names, such as `Int32`, check that the number is in range. The
check doesn't convert the value:

```lisp
(defn seats [(n :type Int32)]
  (str (.GetType n)))

(seats 4)
;=> "System.Int64"
(seats 9999999999)
;error> n must be Int32
```

`nil` is .NET's `null`. A parameter of type `String` refuses it, so say `(or String nil)` where `nil` is allowed. This
is like `string?` in C#, except that Lispish also checks it as the program runs.

Next, the [types tutorial](types-tutorial.md) takes a program from no types to strict mode.
