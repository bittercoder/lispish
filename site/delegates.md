# Delegates, events and out

## Delegates

Give a function where .NET wants a delegate, such as a `Func`, `Action`, `Comparison` or `Predicate`.

```lisp
(import (System.Collections.Generic List))
(define numbers (new List<System.Int32> (list 3 1 2)))
(.Sort numbers (lambda (a b) (- b a)))
(map identity numbers)
;=> (3 2 1)
(.Find numbers (=> x (< x 3)))
;=> 2
```

To make a delegate of a particular type, cast a function to it.

```lisp
(define double (cast System.Func<System.Int32,System.Int32> (=> x (* x 2))))
(.Invoke double 4)
;=> 8
```

## Events

`(add! event handler)` subscribes and `(remove! event handler)` unsubscribes. The event is written `(.Event object)`,
or `Type:Event` for a static one. To remove a handler, give the same function that you added.

```lisp
(define element (new System.Xml.Linq.XElement (System.Xml.Linq.XName:Get "book")))

(define (changed sender args)
  (System.Console:WriteLine "changed"))

(add! (.Changed element) changed)
(.SetValue element "Dune")
;out> changed
(remove! (.Changed element) changed)
(.SetValue element "Emma")
(.Value element)
;=> "Emma"
```

## out and ref parameters

There are no variables to pass by reference. A method with `out` or `ref` parameters returns a list instead: its
result, if it has one, then each output. Leave `out` arguments out of the call.

```lisp
(System.Int32:TryParse "42")
;=> (true 42)
(System.Int32:TryParse "x")
;=> (false 0)
```
