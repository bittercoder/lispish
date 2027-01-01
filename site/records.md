# Records

A record is a named bundle of values, much like a C# `record`, and is a .NET class like one.

`(defrecord name [field...])` defines a constructor called `name` and a test called `name?`. A keyword with a field's
name reads that field.

```lisp
(defrecord book [title pages])

(def b (book "Dune" 412))
b
;=> #<book :title "Dune" :pages 412>
(:title b)
;=> "Dune"
(book? b)
;=> true
(book? "Dune")
;=> false
```

A keyword that names no field is an error, unless you give a default.

```lisp
(defrecord book [title pages])

(:author (book "Dune" 412) "unknown")
;=> "unknown"
(:titel (book "Dune" 412))
;error> :titel: book has no field :titel
```

`{:keys [...]}` takes fields apart, and [`match`](matching-data.md#unions-and-records) takes the whole record apart.

```lisp
(defrecord book [title pages])

(let [{:keys [title pages]} (book "Dune" 412)]
  [title pages])
;=> ["Dune" 412]
```

A string after the name is the record's docstring, which `doc` prints.

```lisp
(defrecord book "A book on the shelf." [title pages])
```

## Typed fields

Write `(field :type T)` to give a field a type, with the types that [parameters](typed-parameters.md) take. The
constructor checks it, and a keyword for a [`defenum`](value-sets.md#named-enums) field becomes the enum's value. A record
can name itself, as in `(next :type (or node nil))`.

```lisp
(defrecord book [title (pages :type Integer)])

(book "Dune" "412")
;error> book: pages must be Integer, but was given "412", a String
```

## Changing a record

You can't change a record. `with` makes a copy that has some fields changed.

```lisp
(defrecord book [title pages])

(def old (book "Dune" 412))
(with old :pages 420)
;=> #<book :title "Dune" :pages 420>
(:pages old)
;=> 412
```

Running `defrecord` again with the same name makes a new type. Records made before it aren't of the new type.

## Equality

Two records of one type are equal when their fields are equal.

```lisp
(defrecord point [x y])
(defrecord size [x y])

(= (point 1 2) (point 1 2))
;=> true
(equals (point 1 2) (size 1 2))
;=> false
(= (point 1 2) (size 1 2))
;error> =: cannot compare
```

`=` throws for records of two types. `equals` returns `false`.

## Records in .NET

.NET is given an object of the record's class, so a record goes wherever an object goes: into a `List<object>`, a method
that takes an interface, or `System.Text.Json`. The class is made the first time .NET needs it.

Each field is a property, named as C# names it: `title` is `Title` and `read-write` is `ReadWrite`. A field with a type
has that type in .NET, and one without is `object`.

```lisp
(defrecord user [name (login-count :type Integer)])

(def u (user "Ann" 3))
(.LoginCount u)
;=> 3
(.ToString u)
;=> "user { Name = Ann, LoginCount = 3 }"
(System.Text.Json.JsonSerializer:Serialize (cast object u))
;=> "{\"Name\":\"Ann\",\"LoginCount\":3}"
```

The class is what C# calls a sealed record. It has value equality, `==`, `Deconstruct` and works with C#'s `with`.
[`defclass`](classes.md) can use the record's name as a type.

`System.Text.Json` writes a record the same way alone, in a list or in a map. To read one back, pass the record's class.

```lisp
(defenum color :red :green)
(defrecord car [(paint :type color) (name :type String)])

(def json (System.Text.Json.JsonSerializer:Serialize (list (car :green "Bo"))))
json
;=> "[{\"Paint\":1,\"Name\":\"Bo\"}]"
(def type (.MakeArrayType (.GetType (cast object (car :red "")))))
(first (expect System.Array (System.Text.Json.JsonSerializer:Deserialize json type)))
;=> #<car :paint :green :name "Bo">
```

A field is read back by the type it is declared with, including lists, vectors, sets, maps and unions. A record's name
can be a type argument.

```lisp
(defunion shape (circle (radius :type Double)) (dot))
(defrecord drawing [(shapes :type (List shape)) note])

(def text (System.Text.Json.JsonSerializer:Serialize (cast object (drawing (list (circle 2.0) (dot)) [1 2]))))
text
;=> "{\"Shapes\":[{\"$type\":\"circle\",\"Radius\":2},{\"$type\":\"dot\"}],\"Note\":[1,2]}"
(System.Text.Json.JsonSerializer:Deserialize<drawing> text)
;=> #<drawing :shapes (#<circle :radius 2.0> #<dot>) :note [1 2]>
(System.Text.Json.JsonSerializer:Deserialize<shape> (System.Text.Json.JsonSerializer:Serialize (circle 1.0)))
;=> #<circle :radius 1.0>
```

`$type` says which case of a union was written, so a case written alone can be read back as the union.

`$type` has to be the first property of the object. If you write the JSON yourself, put it before the fields, or reading
it throws.

JSON says less than Lispish does, so some values come back differently:

- A field with no type, or with a type variable or `(or ...)` of two types, gets JSON's own kinds: an array is a vector,
  an object is a map with string keys and a keyword is a string.
- A field with such a choice of record types, such as `(or car point)`, cannot be read back. Use `defunion`.
- Functions, atoms, pids and other running things cannot be read.
- In the browser, as in the Playground, fields with no type, collection fields and union fields cannot be read back.

Write `:struct` after the name for a record struct.

```lisp
(defrecord point :struct [(x :type Double) (y :type Double)])
```

`(:members ...)` adds methods, computed properties and interfaces, written as in [`defclass`](classes.md).

```lisp
(defrecord square [(side :type Integer)]
  (:members
    (method Area [this] Int32 (* (:side this) (:side this)))))

(.Area (square 3))
;=> 9
```

## Related types

- For a value that is one of several kinds of record, use a [union](unions.md). Its cases' classes extend a class of the
  union's own.
- For state that changes, use [`defclass`](classes.md).
