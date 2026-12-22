# Events, attributes and more

Besides [properties and methods](classes.md), a class can have events, attributes and async methods.

## Events

`(event Name Type)` declares an event. `(raise-event this Name argument...)` raises it. As in C#, only the class
that declares the event can raise it, and others subscribe with [`add!`](delegates.md#events).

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

An event stores its handlers. To decide yourself what subscribing does, give it `add` and `remove` accessors.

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

`(:attributes (Type argument... :Property value...))` puts .NET attributes on a class or interface. Written inside
one, it puts them on a property, event, method, constructor or parameter. Fields can't have attributes. You can
leave `Attribute` off the type's name, if its namespace is `System` or imported.

```lisp
(defclass Job
  (:attributes (Obsolete "use Task instead"))
  (property Title string))

(define attribute
  (first (.GetCustomAttributes (.GetType (new Job)) false)))
(.Message (cast System.ObsoleteAttribute attribute))
;=> "use Task instead"
```

A parameter's attributes follow its type, as in `(name string (:attributes ...))`. Where the type comes from a base
class or interface, they follow the name: `(name (:attributes ...))`. Frameworks that find things by attribute see
these as they would in C#.

## Async methods

A method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` can use `await` in its body. The task then
carries any error. This works in the methods of `defclass`, `definterface` and `reify`. In other methods, and in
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

A method gets `out` and `ref` parameters only from the .NET base class or interface that it implements. You can't
declare them yourself. The method's parameter list leaves out the `out` ones. It returns a list of the result
(unless `void`), then each `out` and `ref` value.

```lisp
(defclass Names
  (:extends System.Runtime.Serialization.SerializationBinder
    (BindToType (this assembly type) nil)
    (BindToName (this type) (list "library" "book"))))   ; two out parameters

(.BindToName (new Names) (typeof string))
;=> ("library" "book")
```

## Limits

Every class, interface and member that you define is public. To keep a helper function or a class to one file, put
it in a [module](modules.md) and leave it out of the exports.

These aren't supported:

- generic classes
- generic constraints or variance in `definterface`
- static abstract members
- `ref` returns
- pointers and `ref struct` types, such as `Span<T>`, in a member that has a body
