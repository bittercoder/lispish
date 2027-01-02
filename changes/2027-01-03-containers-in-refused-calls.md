---
bump: patch
type: fixed
---
A call that is refused for a keyword argument or a parameter rule no longer leaves an atom, a tref or a mutable
dictionary with a type. A call that gives one atom two types now says so, and the atom keeps neither. Strict mode now
looks for these containers inside maps, shapes and tuples, and in declared results.
