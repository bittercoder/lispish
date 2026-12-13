# Your own exceptions

`(defexception Name (field...))` defines a .NET exception class. Make one with a message followed by the values of the
fields, and read each field as a property.

```lisp
(defexception OutOfStock (Item))

(try (throw (new OutOfStock "Sold out" "apples"))
  (catch OutOfStock e
    (list (.Message e) (.Item e))))
;=> ("Sold out" "apples")
```

A field holds any value, unless you give it a type, as in `(Quantity System.Int32)`. `:base` derives from another
exception class, so that a `catch` for the base catches both. The base's fields come first.

```lisp
(defexception OrderError (OrderId))
(defexception PaymentDeclined :base OrderError ((Amount System.Decimal)))

(try (throw (new PaymentDeclined "Card declined" 17 9.99M))
  (catch OrderError e
    (.OrderId e)))
;=> 17
```
