# Modules

A module is a file with names of its own. Its definitions are private unless it exports them. Two modules can define
the same name without a conflict.

## A module file

A file is a module when its first form is `(module name (export ...))`:

```lisp no-run
; strings.lsp
(module acme.strings (export shout))

(defn excite [s] (System.String:Concat s "!"))   ; private
(defn shout [s] (excite (.ToUpper s)))           ; exported
```

`require` evaluates the file and lets you use its exports:

```lisp no-run
(require "strings.lsp" :as s)                              ; s/shout
(require "strings.lsp" :refer (shout))                     ; shout
(require "strings.lsp" :refer (shout) :rename ((shout yell)))  ; yell
```

A relative path starts from the folder of the file that requires it. You write an alias with `/`, because `:` already
means .NET `Type:Member`.

## Trying it here

The browser doesn't have your files. The examples below first write a module with `System.IO.File:WriteAllText`, into
a file system in memory. In a REPL on your own machine, they write the file into the current folder.

```lisp
(System.IO.File:WriteAllText "greetings.lsp" "
  (module demo.greetings (export greet))
  (def mark \\!)
  (defn greet [name] (System.String:Concat name mark))")

(require "greetings.lsp" :as g)
(g/greet "Ada")
;=> "Ada!"
g/mark
;error> g/mark: demo.greetings does not export mark
```

A module's types are named in the same way. Write `s/Point` when the module is required as `s`, or add `Point` to
`:refer`.

You can also write a type with the module's own name, as in `demo.geometry/Point`. This works however you require the
module. The module has to export the type.

```lisp
(System.IO.File:WriteAllText "geometry.lsp" "
  (module demo.geometry (export Point point))
  (defrecord Point [x y])
  (defn point [x y] (Point x y))")

(require "geometry.lsp" :refer (point))
(defn across [(p :type demo.geometry/Point)] :returns Any (:x p))
(across (point 3 4))
;=> 3
```

This works for types, and for the test of a record or a union, such as `demo.geometry/Point?`. To use any other
function or value, you still need `:as` or `:refer`, and `lispish check` reports one that is written this way. If an alias is spelled like a module's name, the alias wins.

`:refer` brings in names without a prefix, and `:rename` gives them other names.

```lisp
(System.IO.File:WriteAllText "maths.lsp" "
  (module demo.maths (export square cube))
  (defn square [x] (* x x))
  (defn cube [x] (* x x x))")

(require "maths.lsp" :refer (square cube) :rename ((cube to-the-third)))
(list (square 3) (to-the-third 3))
;=> (9 27)
```

Referring a name that you've already defined is an error. A name that the language defines, such as `count`, then
[means the module's in your code](names.md#names-the-language-already-has).

```lisp
(System.IO.File:WriteAllText "shapes.lsp" "
  (module demo.shapes (export area))
  (defn area [(side :type Number)] (* side side))")

(defn area [(r :type Number)] (* 3 r r))
(require "shapes.lsp" :refer (area))
;error> require: area is already defined
```

## What can be exported

You can export functions, values, [macros](macros.md), [classes](classes.md) and the functions that `defrecord`
defines. A record's constructor, its test and its readers are separate names, so export each one you want. An
exported macro can use the module's private helpers.

```lisp
(System.IO.File:WriteAllText "shop.lsp" "
  (module demo.shop (export item unless-free Basket))
  (defrecord item [name price])
  (defn free? [i] (= (:price i) 0))
  (defmacro unless-free [i body] `(if (free? ~i) :free ~body))
  (defclass Basket (property Count int))")

(require "shop.lsp" :as shop)
(def pen (shop/item "pen" 2))
(:name pen)
;=> "pen"
(shop/unless-free pen :pay)
;=> :pay
(.FullName (.GetType (new shop/Basket)))
;=> "demo.shop.Basket"
```

A class in a module is in a .NET namespace named after the module, as the last line shows. Two modules can each define
a `Basket`. A class in a file that isn't a module is in the namespace `LispishDefined`.

An importer keeps the class as it was when the module loaded. Defining the class again makes a new .NET type.

## Errors in a module

An [error](error-messages.md) in a module's code is shown with the module's file and source. If you'd rather an
exported function blamed its caller, check its arguments with [`check-arg`](raising-errors.md).
