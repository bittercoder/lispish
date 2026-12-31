# Effects of .NET calls

Reflection doesn't say what a .NET method changes. `declare-dotnet` does, so that [`effect-of`](effects.md) and
`(declare pure)` can tell what your calls do.

```lisp
(declare-dotnet System.Guid
  (member NewGuid :effect :effects))

(defn fresh [] (System.Guid:NewGuid))
(:effect (effect-of fresh))
;=> :effects
```

`:effect` is `:pure`, `:reads` or `:effects`. Write the type's full name. A member that nothing is said of stays `:unknown`. An `:effect` after the
type covers every member that has no line of its own.

```lisp
(declare-dotnet System.IO.Path
  :effect :pure
  (member GetTempFileName :effect :effects)
  (member GetFullPath [path] :effect :reads))
```

`[path]` picks the overload with those parameters. `(of action)` gives a member the effect of the function it takes as
`action`.

An instance member, such as `.Trim`, is known only where the receiver's type is certain: a string that is written out, or
a parameter with a declared type.

Lispish declares some members itself, such as those of `System.String` and `System.Math`. Your editor and `check` warn of a
declaration of a member that .NET doesn't have.

## Type packages

A library can carry declarations for another library's types, in [its `.lsp` files](making-libraries.md). Listing the
package in `project.lsp` is enough.

Your program's declarations win over a package's, and a package's over Lispish's own. Where two packages disagree, the
more cautious effect is used, and your editor warns at a call written `Type:Member`.

A file can name the versions of an assembly that it describes. Its declarations are ignored for other versions.

```lisp
(declare-dotnet-assembly "Wolverine.Http" :versions "[3.0,4.0)")
```

The version range is an example.

## Trusting a package

`:effect :pure` is a claim that nothing checks, and your editor runs pure checks as you type. So it runs a .NET method
only where Lispish itself says that it is pure. A program's or a package's claim changes warnings and hints.

To let the editor run what a package calls pure, name the package in your own editor settings. In VS Code:

```json
"lispish.types.trustedPackages": ["acme.wolverine.types"]
```

It can't be set by a workspace or a project file.
