# Rules between arguments

Some arguments only make sense together, such as a `:path` that is needed when the `:source` is a file. `declare` states
such rules at the start of a function's body, after its doc. A call that breaks one fails, and the editor and `lispish
check` report it before the program runs.

```lisp
(defn fetch [&key (source :net) path url]
  "Reads from the network or a file."
  (declare (require path :when source :file)
           (at-most-one path url))
  (?? path url "nowhere"))

(fetch :url "example.com")
;=> "example.com"
(fetch :source :file)
;error> fetch: :path is required when :source is :file
```

## The rules

| Rule | What it says |
| --- | --- |
| `(only shape :when format :json)` | `shape` may be given only when `format` is `:json` |
| `(require path :when source :file)` | `path` has to be given when `source` is `:file` |
| `(limit role [:worker :task] :when mode :strict)` | `role` takes only these values when `mode` is `:strict` |
| `(exactly-one path url)` | one of the two is given, and no more |
| `(at-most-one path url)` | no more than one is given |
| `(together user password)` | both are given, or neither |

The value after `:when` can be a vector, such as `[:json :edn]`, to match any of them.

Where a parameter takes only some keywords, such as a [`one-of`](type-names.md) or an enum, a value after
`:when` has to be one of them.

The names are the function's own parameters, and except in `limit` each has to be one that can be left out.

## What is looked at

A rule looks at which arguments are written, and at their values. An argument that is written as `nil` counts as
written. A `:when` parameter that isn't written has its default.

Before running, only literal values are compared. A value that has to be worked out is checked when the call is made.

In an editor, completion stops offering an option once a rule excludes it: after `:format :csv`, `:shape` is gone.
Where a `limit` applies, only the values it leaves are offered.

For a test that these rules can't say, use a [`where` type](type-names.md#bounds-and-tests). `signature` includes the rules under
`:rules`.
