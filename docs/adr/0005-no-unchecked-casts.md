# There are no unchecked casts

A value from outside, such as parsed JSON, gets a type through `expect`, `matches?` or `explain`, which look at it. None
of them takes the program's word for a type, as a C# or TypeScript cast or assertion can. `cast` converts a value and is
a different thing.

Checking items is made affordable by collections remembering the type they were found to fit. Lazy sequences are checked
as their items are used.

## Consequences

- A `where` test or a `defconstraint` can depend on things that change, so it runs every time.
- Some types can't be looked into, such as what a `fn` type takes. Those are checked only as far as running can: a
  function is [held to its type](0014-a-function-is-held-to-the-type-it-arrives-at.md) each time it is called.
