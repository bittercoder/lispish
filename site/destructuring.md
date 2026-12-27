# Destructuring

A *pattern* written where a name goes takes a value apart, and names its parts. Patterns are written as in Clojure.

```lisp
(defn greet [[first-name & others] {:keys [title] :or {title "friend"}}]
  (str title " " first-name ", and " (count others) " more"))

(greet ["Ada" "Alan" "Grace"] {})
;=> "friend Ada, and 2 more"
```

Patterns work in `let`, in the parameters of `defn`, `fn`, `defn-async` and `fn-async`, and in the names that `for`,
`doseq` and `loop` bind.

## Vector patterns

`[a b]` names items by position. It takes a vector, a list, a string, `nil` or any other [sequence](sequences.md). A
name with no item is `nil`.

```lisp
(let [[a b c] [1 2]]
  [a b c])
;=> [1 2 nil]

(let [[x [y z] & more :as all] [1 [2 3] 4 5]]
  [x y z more all])
;=> [1 2 3 (4 5) [1 [2 3] 4 5]]
```

`& more` names the items that are left. `:as all` names the whole value. Patterns can be nested.

## Map patterns

In a map pattern, each name is followed by the key to read. `:keys` is short for keys that are spelled like the names.
`:strs` does the same for string keys.

```lisp
(def book {:title "Emma" :year 1815 "isbn" "x1"})

(let [{name :title} book] name)
;=> "Emma"
(let [{:keys [title year]} book] [title year])
;=> ["Emma" 1815]
(let [{:strs [isbn]} book] isbn)
;=> "x1"
```

`:or` gives a value for a key that's missing. `:as` names the whole map.

```lisp
(let [{:keys [title pages] :or {pages 100} :as book} {:title "Emma"}]
  [title pages (count book)])
;=> ["Emma" 100 1]
```

## Options after the other arguments

A map pattern after `&` reads keys and values that are passed one after the other.

```lisp
(defn connect [host & {:keys [port] :or {port 80}}]
  [host port])

(connect "example.org" :port 443)
;=> ["example.org" 443]
```

Use [`&key`](functions.md#named-parameters) instead if an unknown name should be an error. To test a value's shape as
well as take it apart, use [`match`](pattern-matching.md).
