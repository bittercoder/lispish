# Modules

A file whose first form is `(module name (export ...))` is a module. Everything it defines is private
unless it is listed in `export`; the rest of the program never sees the other names, so two modules can
define the same name without conflict.

```lisp
(module acme.strings (export shout))

(define (excite s) (+ s "!"))      ; private
(define (shout s) (excite s))      ; exported
```

## Using a module

```lisp
(require "strings.lsp" :as s)              ; s/shout
(require "strings.lsp" :refer (shout))     ; shout
(require "strings.lsp" :refer (shout) :rename ((shout yell)))
```

- `/` qualifies a name with an alias. (`:` is already .NET `Type:Member`.)
- A module is evaluated once, however many times it is required.
- `require` fails if a referred name is already defined. Module names are unique across the program.
- `load` is for plain files only, and refuses a module.
- A file with no `module` form still loads into the global scope, as before.

## What can be exported

Functions, values, macros, record functions (`defrecord` defines ordinary names, so export the
constructor, predicate and accessors you want), and `defclass` classes. An exported macro may use the
module's private helpers; they resolve in the module where the macro was written.

## Classes

`defclass` inside a module puts the class in a .NET namespace named after the module, so `Todo` in
`acme.todos` is `acme.todos.Todo`. Two modules may each define `Todo`. Classes in files with no module
stay in `LispishDefined`. An importer gets the class as it was when the module loaded; redefining a class
creates a new .NET type.

## Errors

An error in a module's code is shown with the module's file and source, however far away the call that led to it. See
[error messages](errors.md).

A function a module exports can check its arguments and point at the caller's code when they are wrong. See
[raising your own errors](errors.md#raising-your-own).

## Tooling

- `(modules)` lists the names of the loaded modules.
- `(names)` called inside a module lists what that module can see.
- The REPL completes `alias/` with the module's exports.

## Requiring by name

`(require acme.strings :as s)` finds `acme/strings.lsp`: beside the file that asks, then in each folder above
it, then in the folder the program was started in. Give it an unquoted name; a string is still a path.

Modules that ship with the language (`src/Lispish/lib/*.lsp`, embedded in the assembly) are found last, so
`(require common-lisp)` works anywhere, and a file of the same name beside the program is used instead. See
[Common Lisp names](../site/common-lisp.md).

## Reloading

`(require "x.lsp" :as x :reload true)` evaluates the file again and points `x/` at the new definitions.
Other files that required the old version keep it until they reload too.

## REPL

`(in-module acme.strings)` makes what you type run inside that loaded module, with its private names
visible. `(in-module)` goes back to the top level.

## Speed

Code in a module looks up global names (`+`, `<`, ...) without the top level's cache. Recursive `fib 34`
took about 4.1-4.3 s in a module against 3.7 s at the top level, around 12-15% slower. The cache has not been
extended to module scopes.
