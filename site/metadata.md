# Metadata

Metadata is what a definition says about itself for code and tools to read, such as a route or a version. You declare
a key with `defmeta` and give it to a definition in a `(:meta ...)` clause.

```lisp
(defmeta route "Where the function is served."
  [(method :type (one-of :get :post)) (path :type String)]
  :on #{:function})

(defn get-order "Finds one order."
  (:meta (route :get "/orders/{id}") (since "1.0"))
  [(id :type Integer)]
  id)

(:path (meta-of get-order route))
;=> "/orders/{id}"
```

## Declaring a key

A key has parameters like a function's, with [types](typed-parameters.md), defaults and `&key` options. `:on` says
what it can go on: `:function`, `:macro`, `:value`, `:record`, `:union`, `:case`, `:enum`, `:enum-value`, `:class`,
`:field` or `:parameter`. Add `:repeats true` if a definition can have it twice.

The values you give a key are written out: strings, numbers, keywords, names, and vectors or maps of these. Nothing is
run, so your editor checks them as you type. A key that does not exist, a wrong place and a value of the wrong type
are errors.

A key is a name of its module, so you export and require it like any other.

## Where the clause goes

In `defn`, `defmacro`, `defrecord` and `defenum` it follows the name and any doc string. In `def` it follows the name.
In a parameter, field or enum value it comes last.

```lisp
(defmeta secret [] :on #{:parameter :field})

(defrecord Login [name (password (:meta (secret)))])
(defn sign-in [(user :type String) (code (:meta (secret)))] user)

(meta-of Login.password secret)
;=> {}
```

A [union](unions.md) of records takes a clause after its name and at the end of a case. Classes take one as
[class members](class-members.md#attributes) describes, where it also puts .NET attributes on them.

## Built-in keys

| Key | Meaning |
|---|---|
| `(doc "text")` | The doc of a definition that has no doc string |
| `(since "1.0")` | The version it was added in |
| `(deprecated "1.0" :use name)` | [Warns](deprecating.md) when the definition is used |
| `(private)` | A module can't export it |

## Reading metadata

`meta` gives everything on a definition, and `meta-of` gives one key's values, or `nil`. A field or parameter is
written `name.field`. `(names :meta key)` lists what carries a key, and `(meta-keys :function)` lists the keys that
fit.

```lisp
(defmeta owner [(team :type String)] :on #{:function})
(defn pay (:meta (owner "billing")) [(amount :type Integer)] amount)

(meta pay)
;=> {:owner {:team "billing"}}
```

## Modules

A module takes a clause after its name, and `meta-of` reads it by the module's name.

```lisp no-run
; shop.lsp
(module shop (:meta (since "1.0")) (export price))
```

A `doc` entry counts as the doc of a value or an async function that has no doc string.

## Macros

A clause on a call of a macro goes where the macro writes it. If the macro leaves it out, it goes on the one thing
that the expansion defines. Where there is none, or more than one, that is an error.

```lisp
(defmacro constant [name value] `(def ~name ~value))
(constant limit (:meta (since "2.0")) 10)

(:version (meta-of limit since))
;=> "2.0"
```
