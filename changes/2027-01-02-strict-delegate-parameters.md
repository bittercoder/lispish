---
bump: patch
type: fixed
---
Strict mode now knows the parameters of a function given to .NET as a delegate, as in `(.Find words (fn [word] ...))`, `.Sort`, LINQ methods and `(cast System.Func<...> f)`. A value of the wrong type in the function, or a result that the delegate cannot take, is reported by `lispish check` and in the editor.
