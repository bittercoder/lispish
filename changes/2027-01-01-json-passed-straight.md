---
bump: patch
type: fixed
---
A record or union case passed straight to `JsonSerializer` is written as it is in a list: with `$type`, and with
integers of any size, and in the browser with its computed properties. A type argument can be an array or a generic
union, as in `Deserialize<car[]>`. Bad JSON in a record's field says where it is, a number key with text after it is
refused, and an evaluator that wrote records as JSON is freed when disposed. A union of two types with one name prints
with their module names.
