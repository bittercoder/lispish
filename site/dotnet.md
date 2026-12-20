# Calling .NET

Lispish values are .NET values, and you can use .NET types directly: there is nothing to declare or wrap.

## Members

A static member is written `Type:Member`, with the full name of the type. An instance member is written `.Member`,
with the object as the first argument.

```lisp
System.Int32:MaxValue
;=> 2147483647
(System.Math:Max 3 7)
;=> 7
(.ToUpper "lispish")
;=> "LISPISH"
(.Length "lispish")
;=> 7
```

If you are used to .NET, a dot works in place of the colon: `System.Math.Max` is `System.Math:Max`. The longest start of
the name that is a type is the type, so a nested type and a generic type work too. It only applies where nothing is bound
to the name, so a variable or a function with that name wins, and so does one named for the first part of it. Error
messages and completion still use the colon, and it is the form to use where you want no doubt.

```lisp
(System.Math.Max 3 7)
;=> 7
System.Int32.MaxValue
;=> 2147483647
```

A static method without arguments is a function, so call it in parentheses. A method is also a value that you can
pass around.

```lisp
(map System.Math:Abs (list -1 2 -3))
;=> (1 2 3)
```

## Objects

`(new Type argument...)` calls a constructor. `set!` sets a property, field or indexer, written as you would read it.
`doto` runs several steps on one object and gives the object back.

```lisp
(define text (doto (new System.Text.StringBuilder "a")
                   (.Append "b")
                   (.Append 3)))
(.ToString text)
;=> "ab3"
(set! (.Length text) 1)
(.ToString text)
;=> "a"
```

## Finding members

`(reflect Type)` lists a type's members, and `:match` keeps those whose names contain some text.

```lisp
(reflect System.Math :match "Sqrt")
```

Only public types and members can be used. To define your own .NET types, see [Classes and interfaces](classes.md), and for your own exception
types, [Errors and resources](exceptions.md).

To call Lispish from C# instead, see [Embedding Lispish](embedding.md).
