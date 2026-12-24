(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(define (boom v) (first 1))
(f/agg t :n (boom :units))
