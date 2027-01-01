# Asking about types

At the REPL you can ask what a definition is, and find a function by the type that it takes or gives.

```lisp
(defrecord Order "Something bought." [(total :type Integer)])

(doc Order)
;out> (Order total)
;out> A record with the fields total Integer.
;out> Something bought.
```

`doc` also describes an enum, a union, a `deftype` name, a metadata key and a .NET method such as `System.Math:Abs`.
For a definition read from a file, it says where the definition is.

## Listing types

`types` lists the types that you can name. Add a kind to keep only those: `:built-in`, `:record`, `:union`, `:enum`,
`:alias`, `:class`, `:struct`, `:interface` or `:delegate`. `:alias` is a name that `deftype` gave.

```lisp
(defrecord Order [(total :type Integer)])
(deftype Line {:total Integer})

(map :name (types :with :total))
;=> (Line Order)
```

`:implementing` keeps the types that implement an interface or derive from a class, and works on a .NET namespace too.

```lisp
(types System.IO :class :implementing System.IDisposable :limit 3)
```

A type that `types` gives is a value, so `doc` and `values-of` take it.

```lisp
(defenum Colour :red :green)

(values-of (first (types :enum)))
;=> ([:red nil] [:green nil])
```

## Finding functions by type

`(names :accepting T)` lists the functions with a parameter that takes a `T`, and `:returning` lists those that give
one. The closest type comes first. A parameter of `Any` or `Object` takes everything, so it doesn't
count.

```lisp
(defrecord Order [total])
(defn total-of [(o :type Order)] (:total o))

(names :function :accepting Order)
;=> (#<function total-of>)
```

Only declared types are searched, so a function that doesn't [declare](typed-parameters.md) a type isn't found by it.

## Signatures

[`signature`](functions.md#docstrings) gives how a name is called as data. A record's constructor has the types of its
fields and its result. A .NET method has a map for each overload.

```lisp
(defrecord Order [(total :type Integer)])

(:result (first (signature Order)))
;=> "Order"
```
