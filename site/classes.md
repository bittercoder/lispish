# Classes

`defclass` makes a real .NET class. Use one when you need state that changes, methods, or something that .NET code
can call. For plain named data, [records](records.md) are simpler. See also
[interfaces and `reify`](interfaces.md) and [events, attributes and more](class-members.md).

A `property` with a name and a type stores a value. With no constructor written, `new` takes either nothing or a
value for every stored property, in order.

```lisp
(defclass Person
  (property Name string)
  (property Age int))

(def ada (new Person "Ada" 36))
(.Name ada)
;=> "Ada"
(set! (.Age ada) 37)
(.Age ada)
;=> 37
(.Age (new Person))
;=> 0
```

A `method` names its object first, usually `this`. Its return type comes after the parameters. A `static` method
belongs to the class, and you call it as `Name:Method`.

```lisp
(defclass Counter
  (property Count int)
  (constructor [this (start int)]
    (set! (.Count this) start))
  (method Increment [this] void
    (set! (.Count this) (+ (.Count this) 1)))
  (method ToString [this] string
    (System.String:Concat "count " (.ToString (.Count this))))
  (static Twice [(n int)] int
    (* 2 n)))

(def c (new Counter 5))
(.Increment c)
(.ToString c)
;=> "count 6"
(Counter:Twice 21)
;=> 42
```

Types are written as .NET names, such as `System.Text.StringBuilder`, or as `string`, `int`, `long`, `bool`,
`double`, `float`, `decimal`, `byte`, `char`, `short`, `object`, `guid`, `datetime` and `void`.

## Constructors

A `constructor` names the object first, as a method does. A class can have several, with different parameters.
`(:base argument...)`, written before the body, passes arguments to the base class's constructor.

```lisp
(defclass Animal
  (property Name string)
  (constructor [this (name string)]
    (set! (.Name this) name))
  (constructor [this]
    (set! (.Name this) "anonymous")))

(defclass Dog
  (:extends Animal)
  (constructor [this] (:base "Rex")))

(list (.Name (new Animal)) (.Name (new Dog)))
;=> ("anonymous" "Rex")
```

A class with no constructor of its own also gets the constructors of its base class.

## Properties and fields

A property can have its own `get`, `set` and `init` accessors. An indexer is a property called `Item` whose
accessors take an index.

```lisp
(defclass Temperature
  (property Celsius double)
  (property Fahrenheit double
    (get [this] (+ (* (.Celsius this) 1.8) 32))
    (set [this value] (set! (.Celsius this) (/ (- value 32) 1.8)))))

(def t (new Temperature))
(set! (.Fahrenheit t) 212)
(.Celsius t)
;=> 100.0
```

`lispish check` reports a `set!` that gives a property a value of the wrong type, where it can tell the object's class.

```lisp
(defclass Squares
  (property Item string
    (get [this (index int)] (.ToString (* index index)))))

(.Item (new Squares) 3)
;=> "9"
```

`(field Name Type)` declares a public .NET field. You read and set it as you do a property, but it has no accessors.
With `:static` it belongs to the class, and you write it as `Class:Name` or `Class.Name`. Use a property for what
other code will depend on.

```lisp
(defclass Node
  (field Value int)
  (field Next Node)
  (field Count int :static))

(def head (new Node))
(set! head.Value 1)
(set! head.Next (new Node))
(set! head.Next.Value 2)
(set! Node:Count 2)
(list head.Value head.Next.Value head.Next?.Next?.Value Node.Count)
;=> (1 2 nil 2)
```

## Base classes and interfaces

`(:extends Base member...)` derives from a class. `(:implements Interface member...)` implements an interface.
Members inside these clauses take their types from the base or interface, so you write only the names.

```lisp
(defclass ByLength
  (:implements System.Collections.Generic.IComparer<string>
    (Compare [this a b] (- (.Length a) (.Length b)))))

(def words (new System.Collections.Generic.List<string> (list "ccc" "a" "bb")))
(.Sort words (new ByLength))
(System.String:Join " " words)
;=> "a bb ccc"
```

`(base .Method this argument...)` calls the base class's method. You can use it only in the class's own methods.

```lisp
(defclass Animal
  (method ToString [this] string "animal"))

(defclass Dog
  (:extends Animal
    (ToString [this] (System.String:Concat "dog, an " (base .ToString this)))))

(.ToString (new Dog))
;=> "dog, an animal"
```

```lisp
(defclass Animal
  (method ToString [this] string "animal"))

(base .ToString (new Animal))
;error> base can only be used in the methods of a class
```

Where the base class or interface has several overloads of a method, write the parameter types to choose one.

```lisp
(defclass Shouter
  (:extends System.IO.StringWriter
    (Write [this (value string)] (base .Write this (.ToUpper value)))))

(def w (new Shouter))
(.Write w "hi")
(.ToString w)
;=> "HI"
```

You have to implement every abstract member. To restrict which classes can extend yours, see
[closed classes](closed-classes.md).

## Redefining

Running `defclass` again with the same name makes a new .NET type. Objects made earlier keep the old one.
