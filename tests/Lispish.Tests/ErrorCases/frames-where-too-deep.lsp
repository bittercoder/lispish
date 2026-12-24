(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(macroexpand-1 (list 'f/where 't (reduce (lambda (a _) (list '+ :units a)) :units (range 100000))))
