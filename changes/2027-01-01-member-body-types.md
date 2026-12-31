---
bump: patch
type: added
---
`check`, the editor and strict mode now check the bodies of the members of records, unions, classes, `reify` and
`extend`: the values given to typed parameters, keys and properties of `this`, and what a method returns. The editor
completes members of a method's typed parameters. A method of a record that returns `void` is no longer reported as an
unknown name, and nor is the type given to `typeof`.
