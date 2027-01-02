---
bump: patch
type: fixed
---
Taking apart a map that is written in the code, as in `(let [{:keys [name age]} {:name "Ada" :age 36}] ...)`, now gives
each name the type of its own key. It used to give every name the types of all the values. A key that the map does not
have is `nil`, or what `:or` gives for it.
