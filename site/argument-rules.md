# Rules between arguments

Some arguments only make sense together. A function that reads from a file or the network needs a `:path` only when the
source is a file. Types check each argument on its own, so they can't say that.

You can write these rules with `declare`, at the start of the function's body and after its docstring. A call that breaks
a rule is an error. Here `require` says that `path` is needed when `source` is `:file`. `at-most-one` says that you can't pass both `path`
and `url`:

```lisp
(defn fetch [&key (source :net) (path :type (or String nil)) (url :type (or String nil))]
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

There are six rules. The names in them are the function's parameters.

| Rule | What it says |
| --- | --- |
| `(only shape :when format :json)` | `shape` may be given only when `format` is `:json` |
| `(require path :when source :file)` | `path` has to be given when `source` is `:file` |
| `(limit role [:worker :task] :when mode :strict)` | `role` takes only these values when `mode` is `:strict` |
| `(exactly-one path url)` | one of the two is given, and no more |
| `(at-most-one path url)` | no more than one is given |
| `(together user password)` | both are given, or neither |

To apply a rule for any of several values, write a vector after `:when`, such as `[:json :edn]`.

If the `:when` parameter is a [`one-of`](value-sets.md) or an enum, the value after `:when` has to be one of its
values.

Except in `limit`, each parameter that a rule restricts has to be one that callers can leave out.

## When rules are checked

A rule looks at which arguments the call passes, and at their values. Passing `nil` counts as passing the argument. If
the call leaves out the `:when` parameter, its default value is used.

Your editor and `lispish check` report a broken rule without running the program. They can only compare values written
directly in the call. Other values are checked when the program runs.

Your editor also follows the rules when it suggests arguments. With `(only shape :when format :json)`, it stops
suggesting `:shape` once you've typed `:format :csv`. Where a `limit` applies, it suggests only the allowed values.

For a check that these rules can't express, use a [`where` type](type-names.md#constraints-and-tests). To read a
function's rules from code, look at `:rules` in the result of `signature`.
