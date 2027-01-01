---
bump: patch
type: changed
---
`lispish check`, `pack` and `publish` now say how to turn strict mode off when it has reported something. A library can
turn it off for all its files, with `<AssemblyMetadata Include="Lispish.Language" Value=":types :loose" />` in its
`.csproj`, and `lispish upgrade` adds that line to a library from before strict mode was the default. An old form such
as `(define (add a b) ...)` is no longer also reported for values of unknown type.
