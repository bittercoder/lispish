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
(require "strings.lsp" :refer (shout) :rename (shout yell))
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

## Tooling

- `(modules)` lists the names of the loaded modules.
- `(names)` called inside a module lists what that module can see.
- The REPL completes `alias/` with the module's exports.

## Not yet done

Name-based `(require acme.strings)` against a root folder, `:reload`, a REPL `in-module`, and extending the
global-variable cache to module scopes (module code does a slower lookup for global names than global code).
