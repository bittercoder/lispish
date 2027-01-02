# Testing and checking

`lispish test` runs a program's tests. `lispish check` reports mistakes without running the program.

## Writing a test

A test is a `deftest` from the `lispish.testing` module: a name in quotes, then what to check. `is` fails the test
unless what you give it is true.

```lisp
(language :types :loose)   ; the second test passes the wrong type on purpose
(require lispish.testing :refer (deftest is throws?))

(defn total [prices] (reduce + 0 prices))

(deftest "adds the prices"
  (is (= 6 (total (list 1 2 3)))))

(deftest "refuses text"
  (is (throws? (total (list "one")))))
```

`(is (= expected actual))` shows both values when they differ. `(throws? expression)` returns `true` if evaluating the
expression throws. A test body may `await`.

Running a file that only holds tests and definitions with `lispish` is an error. `lispish test` runs the tests.

## Running tests

Put test files in a folder named `tests`, beside [`project.lsp`](projects.md):

```text
shop/
  project.lsp
  app.lsp
  prices.lsp
  tests/
    prices.lsp
```

```sh
lispish test                      # every .lsp file under tests/
lispish test tests/prices.lsp     # one file
lispish test path/to/shop         # another project
```

The project's `:packages` are loaded first. Its `:main` file isn't run, so a test uses
[`require`](modules.md) for what it tests, as in `(require "../prices.lsp")`. Each file has its own interpreter, so
files don't share definitions.

A failure in the background counts too, such as an `is` that fails inside `go`, or a [process](processes.md) that
crashes, even one the test meant to crash. After a file's tests, `lispish test` waits up to two seconds for `go` blocks
and busy processes.

The exit code is 1 if anything fails, a file can't be loaded or there are no tests. Use `lispish-web test` for tests that
need the [web forms](web.md).

## Checking

```sh
lispish check                     # every .lsp file of the project here
lispish check app.lsp             # one file
```

`check` shows the same [warnings and errors as your editor](editor-warnings.md), except hints such as unused names. For
a project it also checks the version of Lispish and loads the packages. Loading packages restores them if you haven't
run [`lispish restore`](projects.md#restoring).

A file that you name is checked with the files that it requires and loads, and a mistake in any of them is reported.
Other files beside it aren't checked, and neither are the files of packages. If it's in a
project's folder, the project's version and packages apply to it. Check a web program with `lispish-web check`, which knows the forms that `lispish-web` adds.

None of your program runs. `check` still reports a wrong type where it can tell the type from the code. In
[strict mode](strict-mode.md), which is on unless a file says `(language :types :loose)`, it also reports places where
it can't tell. A wrong result, such as a total that is off by one, is for a test to find.

The exit code is 1 if there is an error or a warning. A [deprecated name](deprecating.md) is shown and doesn't change
the exit code.
