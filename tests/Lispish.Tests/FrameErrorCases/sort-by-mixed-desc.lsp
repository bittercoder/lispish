(require lispish.frames :as f)
(define n (f/columns :a #("x" 2)))
(f/sort-by n (desc :a))
