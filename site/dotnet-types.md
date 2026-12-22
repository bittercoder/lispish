# Types and conversions

You can give .NET types short names, and Lispish converts your values to the types that .NET methods take.

## Generic types

Type arguments go in angle brackets, with no spaces. An indexer is called `.Item`. You can write C#'s names, such as
`string`, `int` and `long`, wherever a type is named.

```lisp
(define ages (new System.Collections.Generic.Dictionary<string,int>))
(set! (.Item ages "Ada") 36)
(.Item ages "Ada")
;=> 36
```

A generic method takes type arguments the same way. Usually you can leave them out, because they're worked out from
the arguments.

```lisp
(.Length (System.Array:Empty<string>))
;=> 0
```

## import

`import` gives types short names, so you don't have to write full names. `:as` picks the name.

```lisp
(import (System.Collections.Generic List HashSet))
(import System.Text.StringBuilder :as Builder)

(.Count (new HashSet<int> (list 1 1 2)))
;=> 2
(.ToString (new Builder "hi"))
;=> "hi"
```

Importing a namespace on its own, as in `(import System.Text.Json)`, adds its
[extension methods](#collections-and-extension-methods). It doesn't give its types short names: list the types you
want, as above.

## cast and as

A whole number is a `System.Int64`, `1.5` is a `System.Double` and `1.5M` is a `System.Decimal`. See
[Numbers](numbers.md). Lispish converts a number to the type a method takes when the value fits. It doesn't convert
a double or a decimal to a whole number, or a decimal to a double.

`(cast Type value)` converts a value yourself. A cast that can't be done is an error.

```lisp
(cast int 3.7)
;=> 3
(cast char 65)
;=> #\A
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

Both also choose between overloads, when written directly in the argument. The type is forgotten if you store the
result in a variable first.

```lisp
(.Length (System.BitConverter:GetBytes (cast int 1)))   ; GetBytes(int)
;=> 4
(define one (cast int 1))
(.Length (System.BitConverter:GetBytes one))            ; GetBytes(long)
;=> 8
```

## Collections and extension methods

You can pass a Lispish list where .NET wants a collection. Functions such as `map`, `filter` and `first` work on
.NET collections.

```lisp
(import (System.Collections.Generic List))
(define numbers (new List<int> (list 3 1 2)))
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
(apply list (.Where (list 1 2 3) (=> x (> x 1))))
;=> (2 3)
```

For the extension methods of another namespace, import it first:

```lisp
(import System.Text.Json)
(define json (System.Text.Json.JsonDocument:Parse "[1, 2]"))
(.Length (.Deserialize<System.Int32[]> (.RootElement json)))
;=> 2
```
