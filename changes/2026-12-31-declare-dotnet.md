---
bump: minor
type: added
---
`declare-dotnet` says whether a .NET type's members are `:pure`, `:reads` or `:effects`, and Lispish declares some of its
own. A NuGet package can carry declarations for another library. Editors run a .NET method as you type only where
Lispish, or a package that you trust in your own editor settings (`lispish.types.trustedPackages`), says it is pure.
