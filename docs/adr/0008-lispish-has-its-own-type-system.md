# Lispish has its own type system, and .NET is the runtime

A Lispish type need not be one that .NET can say. Every type has a .NET class or interface that carries its values, so
that interop works, and what the carrier cannot say travels with it as data in a `LispishType` attribute. Without this,
a type such as a choice, a bound or a case's result type would be out of reach because .NET has no word for it.

ADR 0004 still holds: a type is a .NET type where it can be.

## Consequences

- To C#, a choice, a protocol or a type argument of a union may show as less than Lispish knows.
- The attribute is read and never run. A reader that does not know its version uses the carrier and says so once.
