# Using LINQ

.NET's LINQ methods work on lists and lazy sequences once you `(import System.Linq)`.

```lisp
(import System.Linq)

(define numbers (list 3 1 2))

(.Sum numbers)
;=> 6
(.Max numbers)
;=> 3
(.Aggregate numbers 0 +)
;=> 6
(map identity (.OrderBy numbers identity))
;=> (1 2 3)
(map identity (.Reverse numbers))
;=> (2 1 3)
```

A .NET result such as that of `.OrderBy` is shown as an object. Passing it through `(map identity ...)` shows its
items.
