# Delegates, events and out

.NET APIs take functions as delegates, raise events, and return extra values through `out` and `ref` parameters.

## Delegates

You can pass a function where .NET wants a delegate, such as a `Func`, `Action`, `Comparison` or `Predicate`.

```lisp
(import (System.Collections.Generic List))
(def (numbers :type System.Collections.Generic.List<int>) (new List<int> (list 3 1 2)))
(.Sort numbers (fn [(a :type Integer) (b :type Integer)] (- b a)))
(map identity numbers)
;=> (3 2 1)
(.Find numbers (fn [x] (< x 3)))
;=> 2
```

To make a delegate of a particular type, cast a function to it. A delegate isn't a Lispish function, so call it
with `.Invoke`.

```lisp
(def double-it (cast System.Func<int,int> (fn [(x :type Integer)] (* x 2))))
(.Invoke double-it 4)
;=> 8
```

## Events

`(add! event handler)` subscribes and `(remove! event handler)` unsubscribes. Write the event as `(.Event object)`,
or as `Type:Event` for a static one. To remove a handler, pass the same function that you added.

```lisp
(def element (new System.Xml.Linq.XElement (System.Xml.Linq.XName:Get "book")))

(defn changed [sender args] :returns nil
  (System.Console:WriteLine "changed"))

(add! (.Changed element) changed)
(.SetValue element "Dune")
;out> changed
(remove! (.Changed element) changed)
(.SetValue element "Emma")
(.Value element)
;=> "Emma"
```

## Errors in callbacks

An error in a function that .NET calls is thrown to the .NET code that called it. A task keeps the error, so `await`
throws it.

```lisp
(try (await (System.Threading.Tasks.Task:Run (as System.Action (fn [] (first 5)))))
  (catch System.Exception e "caught"))
;=> "caught"
```

A thread, a timer or the thread pool has nothing to catch the error. Nor does an event handler that .NET calls on a
thread outside a task. In a script or the REPL, Lispish then prints the error and carries on.

## out and ref parameters

A method with `out` or `ref` parameters returns a list: its result, unless it's `void`, then each `out` and `ref`
value. Leave `out` arguments out of the call.

```lisp
(System.Int32:TryParse "42")
;=> (true 42)
(System.Int32:TryParse "x")
;=> (false 0)
```

You do pass `ref` arguments. The method can't change your variable, so read the new value from the list.

```lisp
(def count 5)
(System.Threading.Interlocked:Increment count)
;=> (6 6)
count
;=> 5
```
