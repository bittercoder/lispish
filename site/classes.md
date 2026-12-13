# Classes and interfaces

`defclass`, `definterface` and `reify` make real .NET types. Use them when you need state that changes, methods, or
something that .NET code can call. For plain named data, [records](records.md) are simpler.

## Classes

A `property` with a name and a type stores a value. With no constructor written, `new` takes either nothing or every
property in order.

```lisp
(defclass Person
  (property Name string)
  (property Age int))

(define ada (new Person "Ada" 36))
(.Name ada)
;=> "Ada"
(set! (.Age ada) 37)
(.Age ada)
;=> 37
(.Age (new Person))
;=> 0
```

A `method` names its object first, usually `this`, and gives its return type after the parameters. A `static` method
belongs to the class and is called as `Name:Method`.

```lisp
(defclass Counter
  (property Count int)
  (constructor (this (start int))
    (set! (.Count this) start))
  (method Increment (this) void
    (set! (.Count this) (+ (.Count this) 1)))
  (method ToString (this) string
    (System.String:Concat "count " (.ToString (.Count this))))
  (static Twice ((n int)) int
    (* 2 n)))

(define c (new Counter 5))
(.Increment c)
(.ToString c)
;=> "count 6"
(Counter:Twice 21)
;=> 42
```

Types are written as .NET names, such as `System.Text.StringBuilder`, or as `string`, `int`, `long`, `bool`,
`double`, `float`, `decimal`, `byte`, `char`, `short`, `object`, `guid`, `datetime` and `void`.

## Properties

A property can have its own accessors: `get`, `set` and `init`. An indexer is a property called `Item` whose
accessors take an index.

```lisp
(defclass Temperature
  (property Celsius double)
  (property Fahrenheit double
    (get (this) (+ (* (.Celsius this) 1.8) 32))
    (set (this value) (set! (.Celsius this) (/ (- value 32) 1.8)))))

(define t (new Temperature))
(set! (.Fahrenheit t) 212)
(.Celsius t)
;=> 100.0
```

## Base classes and interfaces

`(:extends Base member...)` derives from a class, and `(:implements Interface member...)` implements an interface.
The members inside the clause take their types from the base or interface, so you write only the names.

```lisp
(defclass ByLength
  (:implements System.Collections.Generic.IComparer<string>
    (Compare (this a b) (- (.Length a) (.Length b)))))

(define words (new System.Collections.Generic.List<System.String> (list "ccc" "a" "bb")))
(.Sort words (new ByLength))
(System.String:Join " " words)
;=> "a bb ccc"
```

`(base .Method this argument...)` calls the base class's method. You can use it only in the class's own methods.

```lisp
(defclass Animal
  (method ToString (this) string "animal"))

(defclass Dog
  (:extends Animal
    (ToString (this) (System.String:Concat "dog, an " (base .ToString this)))))

(.ToString (new Dog))
;=> "dog, an animal"
```

`(base .ToString animal)` written outside a class is an error:

```lisp
(defclass Animal
  (method ToString (this) string "animal"))

(base .ToString (new Animal))
;error> base can only be used in the methods of a class
```

Every abstract member has to be implemented.

## Events

`(event Name Type)` declares an event. `(raise-event this Name argument...)` raises it, and as in C# only the class
that declares the event can do that. Others subscribe with [`add!`](dotnet.md#events).

```lisp
(defclass Person
  (event Renamed System.EventHandler)
  (property Name string)
  (method Rename (this (name string)) void
    (set! (.Name this) name)
    (raise-event this Renamed this System.EventArgs:Empty)))

(define p (new Person))
(add! (.Renamed p)
  (lambda (sender args) (System.Console:WriteLine (.Name sender))))
(.Rename p "Grace")
;out> Grace
```

## Interfaces

`definterface` declares members without a body, which a class has to implement, and members with a body, which it
gets as defaults.

```lisp
(definterface IShape
  (Area (this) double)
  (property Name string get)
  (Describe (this) string
    (System.String:Concat (.Name this) " of area " (.ToString (.Area this)))))

(defclass Square
  (:implements IShape
    (Area (this) (* (.Side this) (.Side this))))
  (property Side double)
  (property Name string (get (this) "square")))

(.Describe (new Square 3))
;=> "square of area 9"
```

A top-level `property` or `event`, such as `Name` here, satisfies an interface or abstract member of the same name.

An interface can also extend other interfaces, be generic, and have generic methods, static methods and events. This
shows the forms:

```lisp no-run
(definterface IShape<T>
  (:extends System.IDisposable)
  (Area (this) double)
  (Scale<U> (this (by U)) T)                        ; generic method
  (property Name string get set)                    ; get, set and init; get set if none
  (property Kind string (get (this) "shape"))       ; default property
  (event Changed System.EventHandler)
  (static Origin () int 0))
```

## reify

`reify` makes one object of an unnamed class. It takes the same clauses as `defclass`, and its methods can see the
variables around it.

```lisp
(define (by-distance-from target)
  (reify
    (:implements System.Collections.Generic.IComparer<int>
      (Compare (this a b)
        (- (System.Math:Abs (- a target)) (System.Math:Abs (- b target)))))))

(define numbers (new System.Collections.Generic.List<System.Int32> (list 1 9 4 6)))
(.Sort numbers (by-distance-from 5))
(System.String:Join " " numbers)
;=> "4 6 1 9"
```

For a base class with a constructor that takes arguments, give them as `(:args ...)` in the `:extends` clause:

```lisp
(define e (reify (:extends System.Exception (:args "boom"))))
(.Message e)
;=> "boom"
```

## Attributes

`(:attributes (Type argument... :Property value...))` puts .NET attributes on a class, or, written inside them, on a
property, method or parameter. The type can be written without `Attribute` on the end, if its namespace is `System`
or imported.

```lisp
(defclass Job
  (:attributes (Obsolete "use Task instead"))
  (property Title string))

(define attribute
  (first (.GetCustomAttributes (.GetType (new Job)) false)))
(.Message (cast System.ObsoleteAttribute attribute))
;=> "use Task instead"
```

Frameworks that find things by attribute see these as they would in C#.

## Visibility

The classes, interfaces and members you define are public; there is no way to make a member private. What can only be
used from inside is `base` and `raise-event`, as above. To keep a helper function or a class to one file, put it in a
[module](modules.md) and leave it out of the exports.

## Async methods

A method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` can use `await` in its body, and errors are
then carried by the task. In other methods `await` is an error.

```lisp
(defclass Doubler
  (method Run (this (n int)) System.Threading.Tasks.Task<int>
    (await (System.Threading.Tasks.Task:Delay 10))
    (* 2 n)))

(await (.Run (new Doubler) 21))
;=> 42
```

## out and ref parameters

A method with `out` parameters takes only the others, and returns a list of its result (unless `void`) followed by the
`out` and `ref` values, as [calling such a method](dotnet.md#out-and-ref-parameters) does.

## Redefining

Running `defclass` again with the same name makes a new .NET type. Objects made before keep the old one.

## Not supported

Generic classes, generic constraints or variance in `definterface`, static abstract members, `ref` returns, and pointer
or `ref struct` (such as `Span<T>`) parameters.
