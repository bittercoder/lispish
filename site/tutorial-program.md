# Tutorial: writing a program

The [REPL](tutorial-repl.md) forgets your code when you leave it. To keep the till, put it in a project.
A *project* is a folder with a `project.lsp` in it. `lispish new` makes one that you can run and test straight away.
These commands run on your machine, with [Lispish installed](installing.md).

## Make a project

```sh
lispish new console shop
cd shop
lispish test
lispish
```

The test passes. `lispish` on its own runs the project in the current folder, which prints `Hello, world!`. To pass
it words, write them after a dot for the current folder, as in `lispish . Ada`.

## The files

The program is in `src/`, and `project.lsp` names the file that runs:

```lisp no-run
(project shop
  (:lispish "{{series}}")
  (:main "src/app.lsp"))
```

`src/app.lsp` uses `greeting`, a function defined in `src/greeting.lsp`. `(require "greeting.lsp")` loads that file.
It looks in the same folder as `app.lsp`. `*args*` holds the words you passed, and `System.Console:WriteLine` is .NET's
`Console.WriteLine`.

```lisp no-run
(require "greeting.lsp")

(def who (if (empty? *args*) "world" (first *args*)))
(System.Console:WriteLine (greeting who))
```

## Add the till

Put the [first pricing functions](tutorial-functions.md#define-a-function) in a new file, `src/till.lsp`:

```lisp no-run
(defn price [item]
  (if (= item "tea") 3 4))

(defn order-cost [item (cups :type Integer)]
  (* cups (price item)))
```

A test calls your code and checks the result. Write one in `tests/till.lsp`. `deftest` defines a test with a name.
`is` fails the test unless its expression is true.

The first line loads the built-in testing module, and `:refer` lets you write `deftest` and `is` without a prefix. The
second line loads your till.

```lisp no-run
(require lispish.testing :refer (deftest is))
(require "../src/till.lsp")

(deftest "prices two teas"
  (is (= 6 (order-cost "tea" 2))))
```

Run `lispish test` again. It now runs both test files, the one `lispish new` made and yours.

`lispish check` reports mistakes without running the program. More on [projects](projects.md) and
[testing](testing.md).

## Where to go next

The [language pages](language.md) explain each part fully. If you know another language, start with
[coming from another language](coming-from.md).
