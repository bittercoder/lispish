(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(println (map f/column-names (list 5)))
