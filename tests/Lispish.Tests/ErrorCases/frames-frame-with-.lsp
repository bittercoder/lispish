(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/with 5 :x 1)
