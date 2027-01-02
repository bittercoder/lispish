---
bump: patch
type: fixed
---
`lispish check` and the editor now know the parameters of a function given to .NET as a delegate, as in `(.Find words (fn [word] ...))`, `.Sort`, LINQ methods and `(cast System.Func<...> f)`. A value of the wrong type in the function, or a result that the delegate cannot take, is reported, in strict mode or not.
