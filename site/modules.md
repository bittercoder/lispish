# Modules

A module is a file with names of its own. What it defines is private unless it is exported, so two modules can define
the same name without conflict.

## A module file

A file is a module when its first form is `(module name (export ...))`:

```lisp no-run
; strings.lsp
(module acme.strings (export shout))

(define (excite s) (System.String:Concat s "!"))   ; private
(define (shout s) (excite (.ToUpper s)))           ; exported
```

`require` evaluates the file and gives you its exports:

```lisp no-run
(require "strings.lsp" :as s)                              ; s/shout
(require "strings.lsp" :refer (shout))                     ; shout
(require "strings.lsp" :refer (shout) :rename ((shout yell)))  ; yell
```

A path is relative to the file that asks. A name is qualified by an alias with `/`, because `:` already means .NET
`Type:Member`.

## Trying it here

There are no files of yours in the browser, so the examples below first write their module with
`System.IO.File:WriteAllText`, into a file system that lives in memory. Run on your own machine, they write the file
into the current folder.

```lisp
(System.IO.File:WriteAllText "greetings.lsp" "
  (module demo.greetings (export greet))
  (define mark #\\!)
  (define (greet name) (System.String:Concat name mark))")

(require "greetings.lsp" :as g)
(g/greet "Ada")
;=> "Ada!"
g/mark
;error> g/mark: demo.greetings does not export mark
```

`:refer` brings in names without a prefix, and `:rename` gives them other names. A name that is already defined is an
error, not replaced.

```lisp
(System.IO.File:WriteAllText "maths.lsp" "
  (module demo.maths (export square cube))
  (define (square x) (* x x))
  (define (cube x) (* x x x))")

(require "maths.lsp" :refer (square cube) :rename ((cube to-the-third)))
(list (square 3) (to-the-third 3))
;=> (9 27)
```

```lisp
(System.IO.File:WriteAllText "shapes.lsp" "
  (module demo.shapes (export area))
  (define (area side) (* side side))")

(define (area r) (* 3 r r))
(require "shapes.lsp" :refer (area))
;error> require: area is already defined
```

## Loading once

A module is evaluated once, however many times it is required. `:reload true` evaluates it again and points the alias
at the new definitions. Files that required the old version keep it until they reload too.

```lisp
(define (write-version n)
  (System.IO.File:WriteAllText "version.lsp"
    (System.String:Concat "(module demo.version (export number)) (define number " (.ToString n) ")")))

(write-version 1)
(require "version.lsp" :as v)
(write-version 2)
(require "version.lsp" :as v)
v/number
;=> 1
(require "version.lsp" :as v :reload true)
v/number
;=> 2
```

## What can be exported

Functions, values, [macros](macros.md), [classes](classes.md), and the functions that `defrecord` defines. Export each
one you want: a record's constructor, its test and its readers are separate names. An exported macro may use the
module's private helpers.

```lisp
(System.IO.File:WriteAllText "shop.lsp" "
  (module demo.shop (export item item-name unless-free Basket))
  (defrecord item (name price))
  (define (free? i) (= (item-price i) 0))
  (defmacro unless-free (i body) `(if (free? ,i) :free ,body))
  (defclass Basket (property Count int))")

(require "shop.lsp" :as shop)
(define pen (shop/item "pen" 2))
(shop/item-name pen)
;=> "pen"
(shop/unless-free pen :pay)
;=> :pay
(.FullName (.GetType (new shop/Basket)))
;=> "demo.shop.Basket"
```

A class in a module is in a .NET namespace named after the module, as the last line shows, so two modules may each
define a `Basket`.

## Requiring by name

A module can be required by name, without quotes. `(require acme.strings :as s)` looks for `acme/strings.lsp` beside
the file that asks, then in each folder above it, then in the folder the program was started in.

```lisp no-run
(require acme.strings :as s)
(s/shout "hello")
```

Module names are unique across a program: a second file that declares the same name is an error.

## Looking around

`(modules)` lists the names of the loaded modules, and `(names)` called inside a module lists what that module can see.

```lisp
(System.IO.File:WriteAllText "tools.lsp" "(module demo.tools (export))")
(require "tools.lsp")
(modules)
;=> ("demo.tools")
```

In a REPL, `(in-module demo.tools)` makes what you type run inside a loaded module, with its private names visible, and
`(in-module)` goes back. The terminal REPL also completes `alias/` with the module's exports.

## Files that are not modules

A file without a `module` form defines into the global scope. `(load "file.lsp")` runs such a file each time it is
called, and refuses a module.

## Speed

Code in a module looks up global names such as `+` without the cache that top-level code has. A recursive Fibonacci
was around 12-15% slower in a module than at the top level.
