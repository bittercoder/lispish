# Enum values are shown as they are named and accepted however they are spelled

A value of a .NET enum is shown and completed as .NET names it (`:Monday`, `:ReadWrite`). A value of a `defenum` is
shown as the program writes it (`:one-for-one`). Wherever an enum takes or is compared with a keyword, the case of its
letters and its hyphens are ignored, both at run time and in checks made before running.

We used to show .NET values in kebab case (`:read-write`), which made a reader translate between Lispish and the .NET
docs, and compared the values of a `defenum` exactly in some places and loosely in others.

## Considered options

- **Kebab case for every value.** It looks like other Lisps, but a C# reader has to translate, and the split of names
  such as `UTF8Encoding` or `IOException` into words is a guess.
- **Only the .NET spelling.** One shape to learn, but `:monday` is what a Lisp programmer writes first.

## Consequences

- A keyword becomes the enum's value in a parameter, a `def` or a record field declared as the enum. The value looks up
  the keyword key that the enum writes it as, so that declaring a type breaks no lookup.
- A `defenum` can't have two values that differ only by case or hyphens.
- A .NET enum with members that differ only by case takes the exact one, and no other spelling of either.
- The leniency is only for enums. In a map key, a set, `one-of` or `equals`, `:monday` and `:Monday` are different
  keywords. So is an item of a `(List DayOfWeek)`, which stays a keyword.
- Member access is still .NET's: `System.DayOfWeek:Monday` can't be written `System.DayOfWeek:monday`.
