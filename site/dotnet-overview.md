# Lispish and .NET

This section is for when you want a .NET library, or want Lispish inside a C# program. Lispish runs on .NET, so you can
call .NET types without declaring or wrapping anything. `Type:Member` calls a static member, and `.Member` calls a
member of an object:

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "tea")
;=> "TEA"
```

Start with [calling .NET](dotnet.md). It covers creating objects and using their methods and properties. The rest
depends on what you're building.

## Why a Lisp?

[Lisp](https://en.wikipedia.org/wiki/Lisp_%28programming_language%29) is one of the oldest programming languages still in use. John McCarthy designed it at MIT in 1958, and the name is
short for "LISt Processor". Its descendants include Common Lisp, Scheme, Emacs Lisp and Clojure.

The name Lispish is a nod to those list-processing roots. The "ish" is for where it departs from a traditional Lisp. It
adds syntax for .NET, such as `System.Math:Max` for a static member and `.ToUpper` for a method on an object. It also
takes up Clojure's additions to Lisp syntax, such as `[1 2 3]` for a vector and `{:name "Ada"}` for a map.

You already use ideas that Lisp had early. Garbage collection was invented for it. So was a conditional that returns a
value, like C#'s `?:`. Passing functions around as values goes back to its first design.

What still sets Lisp apart is that code is written as lists, the same lists your program works with. `(+ 1 2)` is a
call, and it's also a list of three things. That makes it practical to write code that writes code. A
[macro](macros.md) takes the code you wrote and returns new code to run:

```lisp
(defmacro unless-empty [coll & body]
  `(if (not (empty? ~coll)) (do ~@body)))

(unless-empty [1 2 3] "has items")
;=> "has items"
```

When C# adds a statement such as `await foreach`, you wait for a new version of the language. With macros, you can add
forms like that yourself.

## Using .NET libraries

Some methods need a particular type, such as a `List<int>` or a narrower number. [Types and conversions](dotnet-types.md)
shows how Lispish converts your values and how to name generic types. Read
[delegates, events and out](delegates.md) when a method wants a function, or returns a value through an `out` parameter.

## Lispish inside a C# program

Do you have a C# program that should run scripts or rules? [Embedding Lispish](embedding.md) shows how to run source
and call the functions it defines. Before you rely on it, read about
[errors in a host program](embedding-errors.md), and about [async code and disposal](embedding-lifetime.md).

To offer your own library to those scripts, [write an extension](extensions.md). A function gets the values of its
arguments. If yours needs the code itself, as a macro does, write a [native form](native-forms.md) in C#.

## Classes and interfaces

Define a class when .NET code has to call yours, or when you need methods and state that changes. For plain named data,
a [record](records.md) is simpler.

Start with [classes](classes.md). [Interfaces and `reify`](interfaces.md) covers defining an interface and making a single object that implements
one. Then
[events, attributes and more](class-members.md) covers the other members.

## Web

A Lispish program can serve a web API on ASP.NET Core. Start with [serving HTTP](web.md), then
[services and server setup](web-services.md). [Watching flows over HTTP](web-flows.md) lets a tool see a running
[flow](flows-overview.md), which is a pipeline written as data.
