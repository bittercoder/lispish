# Effects of .NET calls

Lispish can't tell from a .NET method's signature whether it changes something. So a function that calls it usually has
an `:unknown` [effect](effects.md), and can't be declared pure. With `declare-dotnet`, you say what the method does:

```lisp
(declare-dotnet System.Guid
  (member NewGuid :effect :effects))

(defn fresh [] :returns System.Guid (expect System.Guid (System.Guid:NewGuid)))
(:effect (effect-of fresh))
;=> :effects
```

Write the type's full name, then a line for each member. `:effect` can be `:pure`, `:reads` or `:effects`. A member
that you don't declare stays `:unknown`. To set a default for all members of a type, write `:effect` after the type
name:

```lisp
(declare-dotnet System.IO.Path
  :effect :pure
  (member GetTempFileName :effect :effects)
  (member GetFullPath [path] :effect :reads))
```

If a method has overloads, `[path]` chooses the one with those parameters. If a method calls a function that you pass
to it, its effect is whatever that function's effect is. Write `(of action)`, where `action` is the name of the
parameter that takes the function. `List<T>.ForEach` calls the function passed as `action`.

```lisp no-run
(declare-dotnet System.Collections.Generic.List<T>
  (member ForEach [action] :effect (of action)))
```

For an instance member such as `.Trim`, Lispish has to know the type of the object. It knows the type of a string written directly in the code, and of a parameter with a declared type.

Lispish already includes declarations for some types, such as `System.String` and `System.Math`. If you declare a member
that doesn't exist, your editor and `lispish check` warn you.

## Type packages

A package can include declarations for another library's types, in [its `.lsp` files](making-libraries.md). To use them,
list the package in `project.lsp`.

If declarations conflict, yours take priority over a package's, and a package's over Lispish's. If two packages disagree,
the more cautious effect is used. Your editor also warns you about the disagreement at calls written as `Type:Member`.

A file of declarations can say which versions of an assembly it describes. It's ignored for other versions. The version
range below is only an example:

```lisp
(declare-dotnet-assembly "Wolverine.Http" :versions "[3.0,4.0)")
```



## Trusting a package

Nothing verifies that a method you declare `:pure` really is. This matters because your editor runs pure checks while
you type. So it only runs .NET methods that Lispish itself marks as pure. Your declarations, and a package's, only change
warnings and hints.

If you trust a package and want your editor to run its pure methods, add it to your editor settings. In VS Code:

```json
"lispish.types.trustedPackages": ["acme.wolverine.types"]
```

A workspace or a project file can't change this setting.
