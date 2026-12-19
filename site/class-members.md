# Events, attributes and more

## Events

`(event Name Type)` declares an event. `(raise-event this Name argument...)` raises it, and as in C# only the class
that declares the event can do that. Others subscribe with [`add!`](delegates.md#events).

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

An event stores its handlers. To decide what subscribing does instead, give it `add` and `remove` accessors:

```lisp
(defclass Door
  (property Log string)
  (event Opened System.EventHandler
    (add (this handler) (set! (.Log this) "subscribed"))
    (remove (this handler) (set! (.Log this) "unsubscribed"))))

(define door (new Door))
(add! (.Opened door) (lambda (sender args) nil))
(.Log door)
;=> "subscribed"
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

A parameter's attributes follow its type, as in `(name string (:attributes ...))`, or its name where the type comes from
a base class or interface, as in `(name (:attributes ...))`.

Frameworks that find things by attribute see these as they would in C#.

## Visibility

The classes, interfaces and members you define are public; there is no way to make a member private. What can only be
used from inside is [`base`](classes.md#base-classes-and-interfaces) and `raise-event`. To keep a helper function or a class to one file, put it in a
[module](modules.md) and leave it out of the exports.

## Async methods

A method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` can use `await` in its body, and errors are
then carried by the task. This is so for the methods of `defclass`, `definterface` and `reify`. In other methods, and in
one with `out` or `ref` parameters, `await` is an error.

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
`out` and `ref` values, as [calling such a method](delegates.md#out-and-ref-parameters) does.

## Not supported

Generic classes, generic constraints or variance in `definterface`, static abstract members, `ref` returns, and pointer
or `ref struct` (such as `Span<T>`) parameters.
