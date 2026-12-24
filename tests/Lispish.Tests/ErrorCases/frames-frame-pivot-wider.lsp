(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/pivot-wider 5 :names-from :a :values-from :b)
