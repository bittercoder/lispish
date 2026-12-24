(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/pivot-longer t #(:units) :names-to "fruit")
