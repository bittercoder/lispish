# Raising your own errors

`(check-arg parameter test expected)` states what a function needs of an argument. When the test fails, the error
underlines what the caller wrote for it, even if the function is in another file.

```lisp
(define (withdraw balance amount)
  (check-arg amount (> amount 0) "a positive number")
  (- balance amount))

(withdraw 100 30)
;=> 70
(withdraw 100 -5)
;error> withdraw: expected a positive number, got -5
```

```text
error: Bad argument
  ┌─ input:1:15
  │
1 │ (withdraw 100 -5)
  │               ^^ this is an Integer

The withdraw function expects this argument to be:

    a positive number

But this argument has this value:

    -5
```

`(raise-error message option...)` raises such an error wherever it is reached. It and `check-arg` take these options:
`:title`, `:blame` (a parameter of the function), `:expected`, `:actual`, `:label`, `:hint` and `:exception`, for a
.NET exception that `catch` can match by type.

```lisp
(define (area shape)
  (case shape
    :square 1
    (raise-error "Unknown shape" :blame shape :hint "Try :square.")))

(try (area :blob)
  (catch System.Exception e (.Detail e)))
;=> "Unknown shape"
```

```lisp
(defexception OutOfRange (Limit))

(define (roll sides)
  (check-arg sides (< sides 100) "less than 100"
    :exception (new OutOfRange "Too many sides" 100))
  sides)

(try (roll 200)
  (catch OutOfRange e (.Limit e)))
;=> 100
```
