# A container keeps its type and checks each write

An atom, a tref and a mutable dictionary can be changed by any code that holds them. Judging one by its contents when it
is passed as an `(Atom Integer)` says nothing of what it holds later, as code that sees it as a plain `Atom` can put
anything in it. [ADR 0002](0002-types-are-optional-and-checked-as-the-program-runs.md) asks that a declared type can be
trusted. So a container keeps its type, as a [queue](0012-a-queue-keeps-the-type-it-was-made-with.md) does, and every
write is admitted as an argument of a parameter is: checked, and converted where a parameter would convert.

- Types match exactly. An `(Atom Integer)` is not an `(Atom Number)`.
- Only a declared type argument asks for this. A plain `Atom`, `TRef` or `MutableDictionary` takes any, and claims
  nothing.
- A container with no kept type is claimed by the first declaration that admits it, for good. A second, different
  declaration is an error. `matches?`, `match` and `receive` only ask, so they never claim.

Claiming was chosen over asking for the type where the container is made, so that `(atom 0)` can still be passed as an
`(Atom Integer)`. The cost is that what a container takes can depend on which declaration saw it first.

`(Atom Any)` is read as a plain `Atom`: it claims nothing and takes any atom, as every write is checked against the kept
type in any case. A type with variables, such as `(Atom A)`, claims nothing either. Trefs are the same.

Inside `dosync`, a tref is claimed when the transaction commits. The transaction checks its own writes against the claim
before then. One that does not commit claims nothing.

A mutable dictionary is a .NET `Dictionary`, whose writes nothing can intercept, so `mutable-dict` makes a subclass of
it. Its keys and its values are claimed apart, and `Any` for one of them claims nothing there. A dictionary that `new` or
.NET made has the types that .NET gave it: it has to be declared with those, and can't take a bound or a `where` test.
.NET code that holds the subclass as its base class writes without the check.

`lispish check` matches exactly where both types are declared. What it cannot tell, a plain container or one name
passed as two types, it reports in strict mode only.

## .NET arrays and collections keep no type

An `(Array T)`, or a `(Seq T)` over a .NET collection, is checked item by item when it is passed, and .NET can change it
afterwards. This is a documented exception, for these reasons:

- Refusing arrays whose .NET item type is broader than `T` would not close the hole, as a `String[]` can hold `nil` and a
  `long[]` a number outside a bound. It would also reject arrays that Lispish itself makes, such as the `object[]` of
  mixed items.
- Copying the array when it is passed would change its identity, so a write by the function would be lost.
- Checking each item as it is read would not cover the reads that .NET code makes.

`lispish check` reports, in strict mode, a `.SetValue` or an indexed `set!` of a wrong value into a declared array.
