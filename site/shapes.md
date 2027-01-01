# Collections and shapes

A type can say what is inside a value: the items of a list, or the keys of a dictionary. A value that doesn't fit is
reported with the item or key that is wrong.

```lisp
(defn total [(prices :type (List Int32))]
  (reduce + 0 prices))

(total (list 2 3))
;=> 5
(total (list 2 "three"))
;error> item 2 of prices must be Int32, but is "three", a String
```

## Shapes

A shape is written like the dictionary it describes. Any dictionary with those keys and types fits it. `deftype` gives a
type a name, and errors use that name.

```lisp
(deftype Address {:street String :city String :zip (Optional String)})

(defn ship [(to :type Address)]
  (str (:street to) ", " (:city to)))

(ship {:street "1 High Street" :city "Leeds"})
;=> "1 High Street, Leeds"
(ship {:stret "1 High Street" :city "Leeds"})
;error> to has no key :stret
```

`(Optional T)` means the key may be missing. `(or T nil)` means the key is there and may be `nil`.

A dictionary written at the call is checked for keys that the shape doesn't have. One that comes from elsewhere, such as
parsed JSON, may carry more keys, as may one given to a record's field. Your editor completes the keys as you write the dictionary, and after `(:`.

Shapes nest, as in `(List {:id Int32 :total Decimal})`. C# sees a shape as a dictionary.

## Both of two types

`(and A B)` takes a value that is both an `A` and a `B`. Ask for two interfaces or two protocols of one argument, or add
keys to a shape:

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

Two shapes make one shape with the keys of both, and a key that both have must fit both of its types. A combination that
no value can be, such as `(and String Integer)`, is an error where you write it. .NET sees the class of the type if one
of them is a class, otherwise the first interface.

## Private types

A name that starts with `%` stays in the module that declares it, so another module can have a type with the same name.
It can't be exported, made distinct or given type variables.

```lisp
(deftype %Line {:total Integer})
(defn total [(line :type %Line)] (:total line))
```

## Distinct types

A name that `deftype` gives is another way to write the same type, so two names for `Double` take each other's values.
Write `:distinct` to make a type of its own:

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

`(Meters x)` makes a value and checks `x` against `Double`. `(:value m)` reads it back, and `Meters?` tests for one.
Arithmetic is not inherited, so add the numbers that two of them hold and make a new value from the sum. `lispish check`
and your editor report a mix before the program runs.

The type after `:distinct` can be bounded, as in `(deftype Port :distinct (Integer :min 1 :max 65535))`. A distinct type
takes no type variables. .NET sees a record struct with a `Value` property.

## Containers

| Written | Takes |
| --- | --- |
| `(List T)`, `(Vector T)`, `(Set T)` | That collection, with items of type `T` |
| `(Map K V)` | A dictionary with keys of type `K` and values of type `V` |
| `(Array T)` | A .NET array |
| `(Seq T)` | Anything that can be walked |
| `(LazySeq T)` | A lazy sequence |
| `(Tuple A B)` | A list or vector of two items, of types `A` and `B` |
| `(fn [A] B)` | A function |

Items are checked when the value is passed. Those of a lazy sequence are
[checked as they're used](checking-values.md#lazy-sequences-and-large-lists), and those of a .NET sequence that is made
as it's read, such as `File.ReadLines`, aren't checked. A function is checked only for being one, not for what it takes
or returns.

`map`, `filter`, `take`, `range` and the other functions that give a lazy sequence don't give a `List`, and
`lispish check` reports one passed as a `(List T)`. Declare `(Seq T)` where a function only reads the items, and it
takes lists, vectors and lazy sequences alike. `rest` of a vector isn't a `List` either.

Lengths are bounded with `:min-length` and `:max-length`, as in `(List Int32 :min-length 1)`.

## Out parameters

A .NET method with `out` parameters gives a list of the result and each value, so its type is a `Tuple`:

```lisp
(defn parse [(text :type String)] :returns (Tuple Boolean Int32)
  (System.Int32:TryParse text))

(parse "12")
;=> (true 12)
```
