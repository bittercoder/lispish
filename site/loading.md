# Loading modules

`require` evaluates a [module](modules.md) once and remembers it. You can reload it, require it by name, and ask which
modules are loaded.

## Loading once

A module is evaluated once, however many times you require it. `:reload true` evaluates it again and points the alias
at the new definitions. Files that required the old version keep it until they reload too.

```lisp
(defn write-version [n]
  (System.IO.File:WriteAllText "version.lsp"
    (System.String:Concat "(module demo.version (export number)) (def number " (.ToString n) ")")))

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

Two files can't require each other. It's an error that starts `require: circular reference to`.

## Requiring by name

You can require a module by name, without quotes. `(require acme.strings :as s)` looks for `acme/strings.lsp` in these
places, in order:

1. The folder of the file that requires it.
2. Each folder above that one.
3. The folder the program was started in.

```lisp no-run
(require acme.strings :as s)
(s/shout "hello")
```

A module's name must be unique in a program. A second file that declares the same name is an error.

### Built-in modules

The modules that ship with Lispish have names that start `lispish.`. They include
[`lispish.common-lisp`](common-lisp-module.md), [`lispish.frames`](data-frames.md),
[`lispish.duck`](frames-duckdb.md) and [`lispish.stm`](transaction-queues.md).

```lisp
(require lispish.frames :as f)
(f/frame? (f/columns :n [1 2]))
;=> true
```

The prefix is reserved. A `lispish.` name never loads a file, and a file of your own that declares a module such as
`(module lispish.tools)` is an error. Only the name finds a built-in module, so `"frames.lsp"` means a file of yours.

## Looking around

`(modules)` lists the names of the loaded modules. `(names)`, called inside a module, lists what that module can see.

```lisp
(System.IO.File:WriteAllText "tools.lsp" "(module demo.tools (export))")
(require "tools.lsp")
(modules)
;=> ("demo.tools")
```

In a REPL, `(in-module demo.tools)` evaluates what you type inside a loaded module, where its private names are
visible. `(in-module)` goes back. The terminal REPL also completes `alias/` with the module's exports.

## Files that aren't modules

A file without a `module` form defines its names in the global scope. `(load "file.lsp")` runs such a file each time
you call it. `load` throws for a module.

## Speed

Code in a module looks in the module's own names before it reaches global ones such as `+`. This costs a little: a
recursive Fibonacci was about 5% slower in a module than at the top level.
