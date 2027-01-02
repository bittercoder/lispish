# Collections and shapes

Saying that `prices` is a list doesn't stop someone putting a string in it. You can also give a type to what's inside:
the items of a list, or the keys of a dictionary. The error then names the item or key that's wrong.

```lisp
(defn total [(prices :type (List Int32))]
  (reduce + 0 prices))

(total (list 2 3))
;=> 5
(total (list 2 "three"))
;error> item 2 of prices must be Int32, but is "three", a String
```

The function gets the prices as [sized integers](numbers.md#sizes-in-collections), in a copy of the list.

## Shapes

A *shape* is a type for a dictionary. You write it like a dictionary, with a type in place of each value. Any
dictionary with those keys, and values of those types, fits the shape. `deftype` gives the shape a name, and errors use
that name.

```lisp
(deftype Address {:street String :city String :zip (Optional String)})

(defn ship [(to :type Address)]
  (str (:street to) ", " (:city to)))

(ship {:street "1 High Street" :city "Leeds"})
;=> "1 High Street, Leeds"
(ship {:stret "1 High Street" :city "Leeds"})
;error> the type of to does not allow the key :stret
```

The error `the type of to does not allow the key :stret` means that `Address`, the type of `to`, has no `:stret` key.

In this example, `zip` can be left out because its type is `(Optional String)`. Use `(Optional T)` when a key may be
missing. Use `(or T nil)` when the key must be there but its value may be `nil`.

If you write the dictionary directly in the call, a key that the shape doesn't have is an error. Extra keys are
accepted in a dictionary that comes from elsewhere, such as parsed JSON. They're also accepted in a dictionary that you store in a record's field. Your editor suggests the keys while you write the dictionary, and after `(:`.

Shapes nest, as in `(List {:id Int32 :total Decimal})`. C# sees a shape as a dictionary.

### Private types

Two modules might each want a type called `Line` for their own use. Start the name with `%` to keep a type inside the
module that declares it. Another module can then have a type with the same name. A private type can't be exported, made
distinct or given type variables.

```lisp
(deftype %Line {:total Integer})
(defn total [(line :type %Line)] (:total line))
```

## Both of two types

Sometimes a value has to meet two requirements at once, such as having a name and a price. `(and A B)` accepts a value
only if it's both an `A` and a `B`. Here it combines two shapes. It also works with two interfaces or two protocols.

```lisp
(deftype Named {:name String})
(deftype Priced {:price Decimal})

(defn label [(item :type (and Named Priced))]
  (str (:name item) " costs " (:price item)))

(label {:name "tea" :price 3M})
;=> "tea costs 3"
(label {:name "tea"})
;error> item is missing the key :price
```

Two shapes combine into one shape with the keys of both. If both have the same key, its value has to fit both types. A
combination that no value can match, such as `(and String Integer)`, is an error. When you combine a class or interfaces, C# code sees the class if there is one, and otherwise the first interface.

## Distinct types

A height in metres and a height in feet are both numbers, and mixing them up is a bug. A plain `deftype` name doesn't
help, because it's only another name for the same type. Add `:distinct` to make a separate type:

```lisp
(deftype Meters :distinct Double)
(deftype Feet :distinct Double)

(defn climb [(height :type Meters)]
  (str "up " (:value height) " metres"))

(climb (Meters 1.5))
;=> "up 1.5 metres"
(climb (Feet 5.0))
;error> height must be Meters
```

`(Meters x)` creates a value, and checks that `x` is a `Double`. `(:value m)` gets the number back. `(Meters? m)` tests
whether `m` is a `Meters`.

You can't use `+` on two `Meters` values. Add their `:value` numbers, and create a new `Meters` from the sum. Your editor
and `lispish check` report a mix of `Meters` and `Feet` before the program runs.

The type after `:distinct` can have constraints, as in `(deftype Port :distinct (Integer :min 1 :max 65535))`. A
distinct type can't have type variables. To C# code, it's a record struct with a `Value` property.

## Containers

These types describe collections and functions.

| Written | Accepts |
| --- | --- |
| `(List T)`, `(Vector T)`, `(Set T)` | That collection, with items of type `T` |
| `(Map K V)` | A dictionary with keys of type `K` and values of type `V` |
| `(Array T)` | A .NET array |
| `(Seq T)` | Anything you can go through item by item |
| `(LazySeq T)` | A lazy sequence |
| `(Tuple A B)` | A list or vector of two items, of types `A` and `B` |
| `(fn [A] B)` | A function |

Items are checked when the value is passed in. A lazy sequence is different: its items are
[checked as they're used](checking-values.md#lazy-sequences-and-large-lists). Items of a .NET sequence that reads them on
demand, such as `File.ReadLines`, aren't checked. A function is checked
[when it's called](#function-types). A .NET array can be changed after it's passed, and its items aren't checked again.
To keep them from changing, copy it with `vec` and declare `(Vector T)`.

`map`, `filter`, `take` and `range` return a lazy sequence, not a `List`. `lispish check` reports it if you pass one as
a `(List T)`. The result of `rest` on a vector isn't a `List` either. If your function only reads the items, declare
`(Seq T)`. It accepts lists, vectors and lazy sequences.

To limit the number of items, add `:min-length` or `:max-length`, as in `(List Int32 :min-length 1)`.

## Function types

Lispish can't look inside a function to see what it returns. So a function type such as `(fn [Integer] Integer)` accepts
anything that can be called. The types are checked later, at each call.

```lisp
(defn apply-once [(step :type (fn [Integer] Integer))] :returns Any
  (step 1))

(defn label [(n :type Integer)] :returns String
  (str "item " n))

(apply-once inc)
;=> 2
(apply-once label)
;error> apply-once: step must give an Integer, but label gave "item 1", a String
```

Every kind of function is checked, including protocol functions, keywords and maps.

A function inside a vector, list, map, tuple or record is checked in the same way. This works when the function type is
part of the declared type, as in `(Vector (fn [Integer] Integer))`.

```lisp
(defn run-first [(steps :type (Vector (fn [Integer] Integer)))] :returns Any
  ((first steps) 1))

(defn label [(n :type Integer)] :returns String
  (str "item " n))

(run-first [inc])
;=> 2
(run-first [label])
;error> run-first: an item of steps must give an Integer, but label gave "item 1", a String
```

There are two exceptions. A keyword, map, set or vector that stands in for a function inside a collection isn't
checked. Nor are the functions in a .NET array or collection.

An `async` function returns a task, so it doesn't fit a type whose result is `Integer`.

The error points at `label`, where you passed it in. An argument that doesn't fit, as in `(step "a")` inside
`apply-once`, is reported at that argument.

If you don't use the result of a function, write `Any` for it, as in `(fn [Integer] Any)`. A part with a type
variable, such as `A`, isn't checked. Write `Function` for a function with nothing to check.

## Out parameters

A .NET method with `out` parameters returns a list: its result, followed by each `out` value. Use `Tuple` for the
type:

```lisp
(defn parse [(text :type String)] :returns (Tuple Boolean Int32)
  (expect (Tuple Boolean Int32) (System.Int32:TryParse text)))

(parse "12")
;=> (true 12)
```
