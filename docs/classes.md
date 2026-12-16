# Classes and interfaces

`defclass`, `definterface` and `reify` make real .NET types, so .NET code can use them.

## `definterface`

    (definterface IShape<T>
      (:attributes (System.ComponentModel.Description "a shape"))
      (:extends System.IDisposable)
      (Area (this) double)                                   ; abstract
      (Scale<U> (this (by U)) T)                             ; generic method
      (Describe (this) string "a shape")                     ; a body makes a default implementation
      (property Name string get set)                         ; get, set and init; the default is get set
      (property Kind string (get (this) "shape"))            ; default property
      (event Changed System.EventHandler)
      (static Origin () int 0))

## `defclass`

    (defclass Name
      (:attributes ...)
      (:closed)                                  ; abstract, extended only in its module (.NET 11)
      (:extends Base member...)                  ; at most one
      (:implements Interface member...)          ; one clause per interface
      (property Name Type [(:attributes ...)] [accessor...])
      (event Name Type [(:attributes ...)] [accessor...])
      (constructor (this (name Type)...) [(:attributes ...)] [(:base argument...)] body...)
      (method Name (this (name Type)...) ReturnType [(:attributes ...)] body...)
      (static Name ((name Type)...) ReturnType [(:attributes ...)] body...))

- A member of an `:extends` or `:implements` clause takes its types from the base class or interface:
  `(Compare (this a b) ...)`, `(property Count (get (this) 1))`, `(event Changed)`. A type can be written to choose
  between overloads, `(Write (this (value int)) ...)`, and attributes to decorate a parameter,
  `(a (:attributes ...))`.
- A top-level `property` or `event` satisfies an interface or abstract member of the same name.
- Accessors are `(get (this) ...)`, `(set (this value) ...)`, `(init (this value) ...)`, `(add (this handler) ...)`
  and `(remove (this handler) ...)`. A property or event with none stores its value. An indexer is
  `(property Item (get (this index) ...))`.
- A method with `out` parameters takes only the others and returns a list of the result (unless `void`) and then the
  `out` and `ref` values, as calling such a method does.
- A method that returns `Task` or `ValueTask` wraps what its body gives.
- Every abstract member has to be implemented.
- `(base .Method this argument...)` calls the base class's method, including a `protected` one.
- `(raise-event this Name argument...)` raises an event that stores its handlers.
- As in C#, both can only be used in the class's own methods (and functions written inside them), on an object of
  that class, and `raise-event` only on the class that declares the event.

## Async

See [async.md](async.md) for `define-async` and `await` in general.

A method of `defclass`, `definterface` or `reify` that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` can use
`await` in its body, and its errors are then in the task. In any other method, or one with `out` or `ref` parameters,
`await` is an error.

    (defclass Greeter
      (method Greet (this (name string)) System.Threading.Tasks.Task<string>
        (await (lookup name))))

A function made by `define-async` or `async-lambda` gives a `Task<object>`. Given to a delegate or a method that returns
some other kind of task, its result is converted, and one that can't be fails the task. A delegate that returns nothing,
such as an event handler, can't be waited for, so an error in it is given to `Evaluator.UnhandledAsyncError`, which
writes it to standard error unless a host sets it.

## `reify`

    (reify
      (:implements System.Collections.Generic.IComparer<string>
        (Compare (this a b) (- (.Length a) (.Length b)))))

One object of an unnamed class. It takes the same clauses as `defclass` (`:extends` may give constructor arguments
after `(:args ...)`), and its methods see the variables around it.

## Not supported

Generic classes, generic constraints or variance in `definterface`, static abstract members, `ref` returns, and
pointer or `ref struct` (such as `Span<T>`) parameters.
