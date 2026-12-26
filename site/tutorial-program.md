# Tutorial: writing a program

A *project* is a folder with a `project.lsp` in it. `lispish new` makes one that you can run and test straight away.
These commands run on your machine, with [Lispish installed](installing.md).

## Make a project

```sh
lispish new console shop
cd shop
lispish test
lispish
```

The test passes, and the program prints `Hello, world!`. Arguments after `lispish .` reach the program in `*args*`.

## The files

The program is in `src/`, and `project.lsp` names the file that runs:

```lisp no-run
(project shop
  (:lispish "0.3")
  (:main "src/app.lsp"))
```

`src/app.lsp` uses a function from `src/greeting.lsp`:

```lisp no-run
(require "greeting.lsp")

(define who (if (empty? *args*) "world" (first *args*)))
(System.Console:WriteLine (greeting who))
```

## Add the till

Put the pricing code in a new file, `src/till.lsp`:

```lisp no-run
(define (price item)
  (if (= item "tea") 3 4))

(define (order-cost item cups)
  (* cups (price item)))
```

Test it in `tests/till.lsp`. A test is a `deftest`, and `is` fails it unless its expression is true.

```lisp no-run
(require lispish.testing :refer (deftest is))
(require "../src/till.lsp")

(deftest "prices two teas"
  (is (= 6 (order-cost "tea" 2))))
```

Run `lispish test` again. It now runs both files.

`lispish check` reports mistakes without running the program. More on [projects](projects.md) and
[testing](testing.md).

## Where to go next

The [language pages](language.md) explain each part fully. If you know another language, start with
[coming from another language](coming-from.md).
