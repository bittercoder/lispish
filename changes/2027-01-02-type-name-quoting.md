---
bump: patch
type: fixed
---
Writing a .NET type name where a value is needed, such as `(type-name? System.Guid)`, now says to quote it to pass its
name, and editors offer the quote as a quick fix for `type-name?`. The documentation of `type-name?` shows the quote.
