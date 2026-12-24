(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/agg (f/columns :a #(79228162514264337593543950335M 1M)) :s (sum :a))
