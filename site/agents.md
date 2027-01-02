# Lispish for coding agents

Agents have seen little Lispish, so they tend to write Clojure, Common Lisp or C# and call it Lispish. This page is
enough to write a correct first file. Give it to your agent, or have it run `lispish doc agents`.

## Check your work

After each change, run these. `check` reports mistakes without running anything.

```sh
lispish check            # or: lispish check app.lsp
lispish test             # the tests in tests/
lispish fmt              # format every file
lispish app.lsp          # run a file
```

For a web program, use `lispish-web` in place of `lispish`. With `--errors=json` before `check` or a file, each error
is [a line of JSON](errors-as-json.md).

Don't guess a name. Look it up:

```sh
lispish doc reduce              # what a name does
lispish doc --search channel    # names and pages
lispish doc errors.md           # a page
```

Without Lispish installed, search
[the list of names](https://lispish.bittercoder.net/reference/names.txt) and start from
[the index of pages](https://lispish.bittercoder.net/llms.txt).

## Declare types

Strict mode is on by default. `check` reports every value whose type it can't work out, so give your parameters types.

```lisp
(defn total [(prices :type (Vector Integer))] :returns Integer
  (reduce + 0 prices))

(total [3 4])
;=> 7
```

Write `(name :type T)` for a parameter and `:returns T` after the parameters. A result needs `:returns` only when
Lispish can't work it out. [Types](types.md) lists what `T` can be, and [strict mode](strict-mode.md) what is reported.

## Write the code

The syntax is Clojure's: `def`, `defn`, `fn`, `let`, `#(...)`, `[...]` vectors, `{...}` maps, `#{...}` sets, keywords
as functions, `->`, `->>`, destructuring, `loop` and `recur`, `for`, `doseq`, `if-let`, `cond` and atoms.

```lisp
(deftype Order {:item String :quantity Integer})

(defn summary "One line for an order." [(order :type Order)]
  (let [{:keys [item quantity]} order]
    (str quantity " x " item)))

(map summary [{:item "tea" :quantity 2}])
;=> ("2 x tea")
```

Records make a value with named fields. The record's name is also its constructor, with no `->` before it. A keyword
reads a field.

```lisp
(defrecord book [title])

(:title (book "Dune"))
;=> "Dune"
```

[Unions](unions.md) are types with a fixed set of cases, taken apart with `match`. A `match` has to cover every case.

```lisp
(defunion shape
  (circle (radius :type Double))
  (square (side :type Double)))

(defn area [(s :type shape)] :returns Double
  (match s
    (circle r) (* 3.14 r r)
    (square side) (* side side)))

(area (square 2.0))
;=> 4.0
```

## Call .NET

A static member is `Type:Member`, and an instance member is `.Member` with the object first. `new` makes an object.

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "tea")
;=> "TEA"

(.ToString (new System.Text.StringBuilder "tea"))
;=> "tea"
```

[Calling .NET](dotnet.md) has imports, generics and NuGet packages.

## What else there is

Each of these is built in. Read its page before using it.

| For | Start at |
|---|---|
| Projects, packages and tests | [projects](projects.md), [testing](testing.md) |
| Modules | [modules](modules.md) |
| Errors | [throwing and catching](errors.md) |
| Async and processes | [async](async.md), [processes](processes.md) |
| Channels and pipelines | [channels](channels.md), [flows](flows-overview.md) |
| HTTP | [web](web.md) |
| Tables of data | [data frames](data-frames.md) |

Before you finish, read [common mistakes](agent-mistakes.md).
