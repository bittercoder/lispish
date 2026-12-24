(require lispish.frames :as f)
(define n (f/columns :a #("x" 2)))
(f/agg n :m (max :a))
