# A function is held to the type it arrives at

Nothing can be found out about what a function takes or returns by looking at it. A `fn` type therefore accepted any
function and enforced nothing, which [ADR 0002](0002-types-are-optional-and-checked-as-the-program-runs.md) does not
allow of a declared type. So a function that arrives where a `fn` type is declared is copied with that type, and every
call of the copy checks the number of arguments, each argument and the result, as a declaration does. Arguments and
results are converted where a declared parameter or result would be, whatever the function declares, so that what a call
does follows from the `fn` type alone.

- What fits does not change. Anything that can be called does, and `matches?` and `match` hold it to nothing.
- The copy is equal to the function. What is keyed by which function it is uses the original.
- A keyword, map, set or vector has nowhere to keep a type, so it becomes a new function. It is no longer equal to what
  was given, which is the price of checking it.
- The result of an async function is a task, and is checked as one.
- A function that arrives at a second `fn` type is held to both.
- A part with a type variable is not checked, nor is a choice of two `fn` types. A choice that takes the function and
  asks nothing of it, such as `(or (fn [A] B) Function)`, wins.
- A wrong argument or count is blamed on the caller of the function. A wrong result, or a function that cannot take
  the count, is blamed on the function where it was passed in.

This amends [ADR 0005](0005-no-unchecked-casts.md), which said that what a `fn` type takes could not be checked. It is
checked when the function is called, and not when it arrives, so a function that is never called is never found out.
A function inside a value is held too. The immutable collections and records around it are made again, which keeps them
equal to what was given. Each is walked once for a type, so that recursion over one costs no more. An atom, a tref or a
mutable dictionary has what it holds replaced when it is given the type.

A lookup inside a value is not held, as the function made from it would not be equal to it. Nor is a function in a .NET
array or collection, as making another would lose the writes of the code that has the first.
