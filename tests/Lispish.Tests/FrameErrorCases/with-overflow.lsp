(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/with t :x (* :units 79228162514264337593543950335M))
