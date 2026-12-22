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

If you are used to .NET, a dot works in place of the colon: `System.Math.Max` is `System.Math:Max`. It is less precise,
because the dot is also how a chain reads one member after another, so Lispish has to work out where the type's name ends:
the longest start of the name that is a type is the type, so a nested type and a generic type work too. It only applies
where nothing is bound to the name, so a name you define yourself wins. Error messages still use the colon, and it is the
form to use where you want no doubt.

```lisp
(System.Math.Max 3 7)
;=> 7
System.Int32.MaxValue
;=> 2147483647
```

### Chains

What follows a static member, or a variable, is read with `.Member`, one after another, so `text.Length.ToString` is
`(.ToString (.Length text))`. In a call the last part is the method and takes the arguments, and the parts before it are
read.

```lisp
(define text "lispish")
text.Length
;=> 7
(text.Substring 0 4)
;=> "lisp"
(text.ToUpper.Substring 4)
;=> "ISH"
System.String.Empty.Length
;=> 0
```

A method in a chain that takes no arguments is called, as a property is read, so `System.IO.Directory.GetCurrentDirectory.Length`
works. A method that needs arguments has to be called first, and using it as a part of a chain says so and shows the call:
`(System.Math.Acos.CompareTo 10.0)` is an error that suggests `(.CompareTo (System.Math.Acos <d>) 10f)`.

If the first part of the name is a variable, it is the root, and otherwise the root is a type's static member. Nil in the
middle of a chain is an error that says where.

A `?` before a dot gives nil if what is before it is nil, and ends the chain there, without evaluating the arguments.
A `?` before the whole name does so at every dot.

```lisp
(let (text nil)
  text?.Length)
;=> nil
(let (text nil)
  ?text.Substring.Length)
;=> nil
(let (text "lispish")
  ?text.Length.ToString)
;=> "7"
```

The colon form takes both: `?System.Math:Asinh` is allowed, and `System.Environment:CurrentDirectory.Length` is a chain from
the static member.

`set!`, `add!` and `remove!` take a chain as their place: `(set! order.Customer.Name "Ada")`. With `?.` before the last part
they do nothing if what is before it is nil. A chain can be written inside the braces of `$` too, and the editors,
the REPLs and the language server complete each part from the type of the one before it.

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
