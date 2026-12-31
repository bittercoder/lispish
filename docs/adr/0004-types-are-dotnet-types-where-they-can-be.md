# Lispish types are .NET types where they can be

`defrecord` and `defunion` make .NET classes and `defenum` makes a .NET enum, so that C#, serializers and `defclass` can
use them. To Lispish a record is still its own value. The object of its class is made the first time .NET needs one, as
making classes is far slower than defining the record.

## Consequences

- Names have to be valid in C#, so two enum values can't differ only by case or hyphens (see ADR 0001).
- A shape or a set of values written in place has no .NET type of its own. C# sees a dictionary or a keyword.
