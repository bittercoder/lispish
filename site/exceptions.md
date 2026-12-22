# Your own exceptions

`(defexception Name (field...))` defines a .NET exception class, so that code can catch your error by its type. Make one
with a message followed by the values of the fields, and read each field as a property.

```lisp
(defexception OutOfStock (Item))

(try (throw (new OutOfStock "Sold out" "apples"))
  (catch OutOfStock e
    (list (.Message e) (.Item e))))
;=> ("Sold out" "apples")
```

## Fields and base classes

A field holds any value unless you give it a type, as in `(Quantity System.Int32)`. `:base` derives from another
exception class, so a `catch` for the base catches both. The base's fields come first.

```lisp
(defexception OrderError (OrderId))
(defexception PaymentDeclined :base OrderError ((Amount System.Decimal)))

(try (throw (new PaymentDeclined "Card declined" 17 9.99M))
  (catch OrderError e
    (.OrderId e)))
;=> 17
```

The base can be a .NET exception too, such as `System.ArgumentException`, unless it's sealed. A field can't have the name
of a member the base already has.

You can pass an inner exception as a last argument. Running `defexception` again makes a new class, which doesn't catch
exceptions of the old one.
