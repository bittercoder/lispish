# Calling .NET

Lispish runs on .NET, and you can use .NET types directly from your code. You don't declare or wrap anything.

## Members

A static member is written `Type:Member`, with the full name of the type. An instance member is written `.Member`,
and the object is the first argument.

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

A static method is a function, so you can pass it to another function. One without arguments still needs
parentheses to call it, as in `(System.Guid:NewGuid)`.

```lisp
(map System.Math:Abs (list -1 2 -3))
;=> (1 2 3)
```

A dot also works in place of the colon, so `System.Math.Max` is `System.Math:Max`. A name you define yourself wins
over the dot form. Use the colon when you want no doubt, as error messages do.

```lisp
(System.Math.Max 3 7)
;=> 7
System.Int32.MaxValue
;=> 2147483647
```

With the dot form, the longest start of the name that is a type is taken as the type. This works with nested and
generic types too.

## Chains

A *chain* reads one member after another, starting from a variable or a static member. In a call, the last part is
the method and takes the arguments.

```lisp
(def text "lispish")
text.Length
;=> 7
(text.Substring 0 4)
;=> "lisp"
(text.ToUpper.Substring 4)
;=> "ISH"
System.String.Empty.Length
;=> 0
```

A method in the middle of a chain is called if it takes no arguments, as in
`System.IO.Directory.GetCurrentDirectory.Length`. A method that needs arguments has to be called first:
`(System.Math.Acos.CompareTo 10.0)` is an error that shows how to write the call.

Reading a member of `nil` is an error that says where:

```lisp
(let [text nil]
  text.Length)
;error> .Length was read from nil in text.Length; write ?. to give nil along
```

A `?` before a dot returns `nil` if the value before it is `nil`. The chain ends there, and the arguments aren't
evaluated. A `?` before the whole name does this at every dot.

```lisp
(let [text nil]
  text?.Length)
;=> nil
(let [text nil]
  ?text.Substring.Length)
;=> nil
(let [text "lispish"]
  ?text.Length.ToString)
;=> "7"
```

`set!`, `add!` and `remove!` take a chain as their target, as in `(set! order.Customer.Name "Ada")`. With `?.`
before the last part, they do nothing if the value before it is `nil`. Chains also work inside the braces of
[`$` strings](interpolation.md).
The editors, REPLs and language server complete each part from the type of the one before it.

## Objects

`(new Type argument...)` calls a constructor. `set!` sets a property, field or indexer, written the same way you
read it. `doto` runs several steps on one object and returns the object.

```lisp
(def text (doto (new System.Text.StringBuilder "a")
                (.Append "b")
                (.Append 3)))
(.ToString text)
;=> "ab3"
(set! (.Length text) 1)
(.ToString text)
;=> "a"
```

## Finding members

`(reflect Type)` lists a type's members. `:match` keeps those whose names contain some text, ignoring case.

```lisp
(reflect System.Math :match "Sqrt")
```

A member that may give or take `null` in C# is shown with `(or T nil)`. A `params` parameter is shown after `&`, and
one that C# lets you leave out after `optional`.

```lisp
(reflect System.Environment :match "GetEnvironmentVariable")
```

You can use only public types and members. To define your own types, see [Classes](classes.md), and
[`defexception`](exceptions.md) for exception types. To call Lispish from C#, see [Embedding Lispish](embedding.md).
