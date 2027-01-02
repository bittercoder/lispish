---
bump: patch
type: changed
---
Editor help says more about types. A type that takes bounds, such as `Integer`, shows how they are written:
`(Integer [:min n] [:max n])`. A constraint such as `:min` keeps its help while you write its value. Help for a
function of your own shows its first part, such as `(defn area [width]`, without the body.
