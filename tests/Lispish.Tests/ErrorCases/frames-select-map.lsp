(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(println (map (lambda (d) (f/select d :unit)) (list t)))
