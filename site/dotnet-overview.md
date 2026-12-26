# Lispish and .NET

Lispish runs on .NET, so you can use .NET types directly. A static member is written `Type:Member`, and an instance
member `.Member`.

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "tea")
;=> "TEA"
```

## Calling .NET

[Calling .NET](dotnet.md) covers constructors, methods and properties. See [types and conversions](dotnet-types.md) and
[delegates, events and out](delegates.md) when a method needs more.

## Classes

[`defclass`](classes.md) makes a real .NET class, and [`definterface`](interfaces.md) makes a .NET interface.

## Inside a C# program

[Embedding Lispish](embedding.md) lets a .NET program run source and call the functions it defines. Read about
[errors in a host program](embedding-errors.md) before you rely on it.

## Web

A Lispish program can [serve HTTP](web.md) on ASP.NET Core.
