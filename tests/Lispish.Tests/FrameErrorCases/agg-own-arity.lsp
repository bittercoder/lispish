(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(define (two a b) a)
(f/agg t :n (two :units))
