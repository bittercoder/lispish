# Lispish

Lispish is a Lisp in the style of Clojure, running on .NET 11 (and .NET 10). It is an interpreter written in C#: you can use it from
a REPL or run `.lsp` files with it, and call .NET libraries directly.

The examples on these pages run in your browser. Change the code and watch the result change.

```lisp
(define (square x) (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.Console:WriteLine (System.String:Join ", " (list "a" "b" "c")))
;out> a, b, c
```

## Where to start

New to Lisp? Read these in order. They assume that you know C#, and nothing about Lisp.

1. [S-expressions](s-expressions.md): the syntax, all of it.
2. [Forms and evaluation](forms.md): how code is run.
3. [Defining names](names.md), [Functions](functions.md) and [Quoting](quoting.md).

After those, take whichever chapter you need from [all the pages](#all-pages). [Getting started](getting-started.md) says how to
run the examples and install Lispish.
There are also guides to [serving web APIs](web.md), [formatting code](formatter.md), [Parinfer](parinfer.md) and [setting up an editor](editor-setup.md).

## If you know Clojure

Forms have Clojure's shapes, with parentheses where Clojure has square brackets: `(let (x 1) x)`, not
`(let [x 1] x)`. The main differences to expect:

- Definitions use `define`, and anonymous functions use `lambda` or `=>`.
- Vectors, maps and sets have literals: `#(1 2 3)`, `{:a 1}` and `#{1 2}`. As in Clojure they never change and their
  items are evaluated, but a vector is written with `#(` and not `[`. Changeable .NET collections are `mutable-dict`
  and `mutable-set`.
- Numbers, strings and characters are .NET values, and `#\a` is how a character is written.

```lisp
(define (add-tax price) (* price 1.15M))
(map add-tax (list 10 20))
;=> (11.50M 23.00M)

(map (=> x (+ x 1)) (list 1 2 3))
;=> (2 3 4)
```

## Coming from C#

Code is written as lists, with the operator or function first: `(+ 1 2)` rather than `1 + 2`. A .NET static member is
written `Type:Member`, and an instance member is written `.Member` with the object as its first argument.

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "lispish")
;=> "LISPISH"
```

| C# | Lispish |
| --- | --- |
| `Math.Max(a, b)` | `(System.Math:Max a b)` |
| `text.ToUpper()` | `(.ToUpper text)` |
| `new StringBuilder()` | `(new System.Text.StringBuilder)` |
| `var x = 1;` | `(define x 1)` |
| `x => x * 2` | `(=> x (* x 2))` |
| `test ? a : b` | `(if test a b)` |
| `$"Hello {name}"` | `($ "Hello {name}")` |

The [reference](reference/index.md) lists every name the language has, with how a call is written, what it does, its definition
and, for a macro, what a call of it expands to.

## All pages


- [Getting started](getting-started.md): running the examples, installing, the terminal REPL and running files

### Tools

- [Formatting code](formatter.md): `lispish fmt`
- [Parinfer](parinfer.md): brackets that follow the indentation, in the editors and as functions
- [Editor setup](editor-setup.md): the language server and VS Code
- [Editor warnings](editor-warnings.md): what the language server warns about
- [Debugging](debugging.md): breakpoints, stepping and inspecting a program, including the language's own library

### Lisp for C# developers

- [S-expressions](s-expressions.md): the syntax, all of it
- [Forms and evaluation](forms.md): how code is evaluated
- [Defining names](names.md): `define` and names
- [Naming conventions](naming-conventions.md): verbs and nouns, `?`, `!` and `-async`
- [Functions](functions.md): defining functions and their parameters
- [Quoting: code as data](quoting.md): code as data

### Values

- [Values and literals](values.md): literals and what evaluates to itself
- [Numbers](numbers.md): number types and arithmetic
- [Strings and characters](characters.md): strings and characters
- [True, false, nil and equality](truth.md): true, false, `nil` and equality
- [Keywords and symbols](keywords.md): keywords and symbols
- [Lists](lists.md): immutable lists and pairs

### Functions and control flow

- [Conditionals](conditionals.md): `if`, `when`, `cond` and `case`
- [Pattern matching](pattern-matching.md): `match`
- [Functions as values](lambdas.md): functions as values
- [Pipelines](pipelines.md): `->` and `->>`
- [Loops and recursion](recursion.md): loops and tail calls

### Sequences and collections

- [Sequences](sequences.md): working with anything read an item at a time
- [Lazy sequences](lazy.md): sequences worked out as they are asked for
- [Using LINQ](linq.md): .NET's LINQ methods
- [Collections](collections.md): vectors, maps, sets and atoms, and the changeable dictionaries and sets

### Strings and formatting

- [Building strings](strings.md): building and padding strings
- [String interpolation](interpolation.md): `$`
- [format, cj-format and cl-format](format.md): `format`, `cj-format` and `cl-format`
- [fstr: strings from forms](fstr.md): strings from directive forms

### Macros

- [Writing macros](macros.md): writing macros
- [Templates and names](templates.md): backquote and unique names
- [Taking arguments apart](macro-arguments.md): taking arguments apart

### Records and dispatch

- [Records](records.md): named bundles of values
- [Unions](unions.md): closed sets of cases
- [Generic functions](generics.md): dispatch on the types of all arguments
- [Protocols](protocols.md): named sets of generic functions

### Errors and resources

- [Throwing and catching](errors.md): `try`, `catch` and `throw`
- [Error messages](error-messages.md): reading errors
- [Raising your own errors](raising-errors.md): errors with good messages of your own
- [Your own exceptions](exceptions.md): your own exception types
- [Cleaning up](resources.md): cleaning up with `finally` and `using`

### Working with .NET

- [Calling .NET](dotnet.md): calling .NET
- [Types and conversions](dotnet-types.md): generic types, short names and conversions
- [Delegates, events and out](delegates.md): delegates, events and `out` parameters
- [Embedding Lispish](embedding.md): running Lispish from a C# program

### Classes and interfaces

- [Classes](classes.md): `defclass`
- [Interfaces and reify](interfaces.md): `definterface` and `reify`
- [Events, attributes and more](class-members.md): events, attributes and other members

### Larger programs

- [Modules](modules.md): names of their own for each file
- [Loading modules](loading.md): `load`, `require` and reloading
- [Common Lisp names](common-lisp.md): the Common Lisp module
- [Async](async.md): `await` and async functions
- [Async with .NET](async-dotnet.md): async with .NET APIs and hosts
- [Processes](processes.md): processes, mailboxes and supervisors

### Web

- [Serving HTTP](web.md): web APIs with `lispish-web`

### In the browser

- [Browser limitations](browser.md): what differs in the browser
- [REPL](repl.md): a REPL in the page
