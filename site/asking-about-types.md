# Asking about types

You're working with a record called `Order` that someone else wrote. What fields does it have, and which functions
accept one? You can ask these questions at the REPL. Start with `doc`:

```lisp
(defrecord Order "Something bought." [(total :type Integer)])

(doc Order)
;out> (Order total)
;out> A record with the fields total Integer.
;out> Something bought.
```

`doc` also describes an enum, a union, a `deftype` name, a metadata key and a .NET method such as `System.Math:Abs`.
For a definition loaded from a file, it shows where the definition is.

## Listing types

`types` lists the types that you can use. To list only one kind, add `:built-in`, `:record`, `:union`, `:enum`,
`:alias`, `:class`, `:struct`, `:interface` or `:delegate`. An `:alias` is a name that you made with `deftype`.

`:with` keeps the types that have a certain field or key:

```lisp
(defrecord Order [(total :type Integer)])
(deftype Line {:total Integer})

(map :name (types :with :total))
;=> (Line Order)
```

`:implementing` keeps the types that implement an interface or derive from a class. You can also give `types` a .NET
namespace, such as `System.IO`, to search it. `:limit` is the largest number of items to return.

```lisp
(types System.IO :class :implementing System.IDisposable :limit 3)
```

Each item that `types` returns is a value that you can pass to `doc` or `values-of`.

```lisp
(defenum Colour :red :green)

(values-of (first (types :enum)))
;=> ([:red nil] [:green nil])
```

## Finding functions by type

`(names :accepting T)` lists the functions that have a parameter for a `T`. `:returning` lists the functions that
return one. The closest matches come first. Parameters of type `Any` or `Object` don't count, because they accept
everything.

```lisp
(defrecord Order [(total :type Integer)])
(defn total-of [(o :type Order)] (:total o))

(names :function :accepting Order)
;=> (#<function total-of>)
```

This only searches [declared types](typed-parameters.md). A function with no types written on it isn't found.

## Signatures

[`signature`](functions.md#docstrings) returns, as data, how to call something: its parameters and its result. For a
record, these are the types of its fields and the record itself. For a .NET method, there's a dictionary for each
overload.

```lisp
(defrecord Order [(total :type Integer)])

(:result (first (signature Order)))
;=> "Order"
```
