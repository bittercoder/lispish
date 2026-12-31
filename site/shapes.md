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

Every item is checked, each time the value is passed. The items of a lazy sequence, and of a .NET sequence that is made
as it is read, aren't checked. A function is checked only for being one, not for what it takes or gives.

Lengths are bounded with `:min-length` and `:max-length`, as in `(List Int32 :min-length 1)`.

## Out parameters

A .NET method with `out` parameters gives a list of the result and each value, so its type is a `Tuple`:

```lisp
(defn parse [(text :type String)] :returns (Tuple Boolean Int32)
  (System.Int32:TryParse text))

(parse "12")
;=> (true 12)
```
