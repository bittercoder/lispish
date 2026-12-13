# Types and conversions

## Generic types

Type arguments go in angle brackets, with no spaces. An indexer is called `.Item`. C#'s names for types, such as
`string`, `int` and `long`, can be written wherever a type is named.

```lisp
(define ages (new System.Collections.Generic.Dictionary<System.String,System.Int32>))
(set! (.Item ages "Ada") 36)
(.Item ages "Ada")
;=> 36
```

A generic method can be given its type arguments the same way, though usually they are worked out from the arguments.

```lisp
(.Length (System.Array:Empty<System.String>))
;=> 0
```

## import

Full names get long. `import` gives types short names, and `:as` picks the name.

```lisp
(import (System.Collections.Generic List HashSet))
(import System.Text.StringBuilder :as Builder)

(.Count (new HashSet<System.Int32> (list 1 1 2)))
;=> 2
(.ToString (new Builder "hi"))
;=> "hi"
```

## cast and as

A whole number is a `System.Int64` and a decimal-point number is a `System.Decimal`
(see [Values and literals](values.md)). Lispish converts arguments to what a method wants when the value fits. Use
`(cast Type value)` to convert a value yourself, or to choose between overloads. A cast that cannot be done is an
error.

```lisp
(cast System.Int32 3.7)
;=> 3
(cast System.Char 65)
;=> #\A
(cast System.Int32 "three")
;error> cannot cast "three" to System.Int32
```

`(as Type value)` never changes a value: it gives `nil` if the value cannot be passed as that type. Both say which
type a method sees, so write them directly in the argument.

```lisp
(as System.String "a")
;=> "a"
(as System.String 5)
;=> nil
```

## Sequences and extension methods

A Lispish list can be passed where .NET wants a collection, and the functions such as `map`, `filter` and `first`
work on .NET collections.

```lisp
(import (System.Collections.Generic List))
(define numbers (new List<System.Int32> (list 3 1 2)))
(.Sort numbers)
(map identity numbers)
;=> (1 2 3)
(System.String:Join "-" numbers)
;=> "1-2-3"
```

`.Name` also calls the extension methods of `System.Linq`. For those of another namespace, import it first, as in
`(import System.Text.Json)`. A lazy result from .NET prints as an object; turn it into a list to see it.

```lisp
(.Sum (list 1 2 3))
;=> 6
(apply list (.Where (list 1 2 3) (=> x (> x 1))))
;=> (2 3)
```
