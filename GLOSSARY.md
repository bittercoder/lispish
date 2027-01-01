# Glossary

The terms of Lispish's type system. How each feature is used is in the Types chapter of `site/`.

## Types

- **Type**: a description of the values something accepts or gives, written after `:type` or `:returns`. _Avoid_: kind,
  contract.
- **Built-in type**: a type that Lispish names itself, such as `Integer` or `(List T)`.
- **Declared type**: a type that the program wrote. **Inferred type**: one that the checker works out.
- **Constraint**: a keyword that narrows a type, such as `:min`, built in or declared with `defconstraint`. _Avoid_:
  validator, refinement.
- **`where` type**: a type narrowed by a test function, which only running can answer.
- **Set of values**: the values a `one-of` or `suggest` type lists. A `one-of` refuses other values and a `suggest` does
  not. _Avoid_: literal type.
- **Enum**: a set of values with a name, made by `defenum` or by .NET.
- **Shape**: the keys of a dictionary and the type of each, written as a dictionary. _Avoid_: schema, interface.
- **Sum**: a union of named cases, made by `defunion`. A value says which case it is. _Avoid_: tagged union, variant.
- **Case**: one of a sum's alternatives, with its fields. It is also a type, within the sum's.
- **Choice**: the type `(or A B)`, which takes a value of any of its members without wrapping it. _Avoid_: untagged
  union.
- **Distinct type**: a type made by `(deftype Name :distinct T)`, whose values hold a `T` and pass as nothing else.
  _Avoid_: newtype, brand.
- **Type variable**: a name, such as `A` in `first-or<A>`, for a type that each call settles.
- **Computed type**: a type worked out from another, such as `(Omit Order :id)`.
- **Signature**: a function's parameters, their types and its result.
- **Argument rule**: a rule in `declare` about which arguments may be given together.
- **Effect**: what a function does besides returning a result: `:pure`, `:reads`, `:effects` or `:unknown`.

## Checking

- **Check as it runs**: the test of a value against a declared type at a call. _Avoid_: runtime validation.
- **Check before running**: what `lispish check` and editors report without running the program. _Avoid_: compile,
  compile-time check.
- **Checker**: the code that checks before running.
- **Known**, **checked later**, **unknown**: how sure a result's type is. It is known before running, answered only by
  running (a `where` type), or nothing says it.
- **Narrowing**: a test giving a name a more exact type in the code that only runs when it passed or failed.
- **Language settings**: what `(language ...)` in a file, or `(:language ...)` in `project.lsp`, says of how the file
  is judged. A file's own come before its project's, which come before the default. The default of `:types` is `:strict`.
- **Strict mode**: the setting under which checking before running also reports what it can't tell. It is on unless turned off. It never changes how
  a program runs.
- **Strict-clean**: a file that strict mode reports nothing on.
- **Remembered check**: the note a collection keeps that its items were found to fit a type.
- **Typed macro**: a macro whose shape gives its parts types, so that a call is checked as it is written.
- **Declaration of a .NET type**: what `declare-dotnet` says of its members, such as their effects.
- **Type package**: a package that carries declarations for another library's types.
