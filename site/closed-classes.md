# Closed classes

A closed class can only be extended where it's defined, so `match` can check that you handled every subclass. It's C#
15's `closed class`, written as a clause of [`defclass`](classes.md). It needs .NET 11.

```lisp
(defclass Vehicle (:closed))
(defclass Car (:extends Vehicle))
(defclass Bike (:extends Vehicle))

(define (wheels v)
  (match v
    (Car c) 4
    (Bike b) 2))

(wheels (new Bike))
;=> 2
```

Use a [union](unions.md) when the cases are only data. Use a closed class when they need to share a base class.

## Checking the cases

Leaving out a subclass is an error unless you write `:else` or a pattern for the base class.

```lisp
(defclass Vehicle (:closed))
(defclass Car (:extends Vehicle))
(defclass Bike (:extends Vehicle))

(match (new Bike)
  (Car c) 4)
;error> match: not exhaustive, missing Bike
```

The check happens each time the `match` runs. Where a subclass is closed too, you can cover it with patterns for its own
subclasses.

## Who can extend it

A closed class is abstract, so you can't make one with `new`. It carries C#'s `IsClosedTypeAttribute`, so C# 15 treats
it as closed.

Only the module that defines a closed class can extend it. `match` also works on a closed class declared in C#, checking
the subclasses in its assembly, but Lispish code can't extend one.
