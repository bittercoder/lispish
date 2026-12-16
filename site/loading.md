# Loading modules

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

## Requiring by name

A module can be required by name, without quotes. `(require acme.strings :as s)` looks for `acme/strings.lsp` beside
the file that asks, then in each folder above it, then in the folder the program was started in.

```lisp no-run
(require acme.strings :as s)
(s/shout "hello")
```

A module that ships with the language is looked for last, so a file of the same name is used instead. The one there is [`common-lisp`](common-lisp.md).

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
