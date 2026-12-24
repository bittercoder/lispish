(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/fill-missing 5 :a 1)
