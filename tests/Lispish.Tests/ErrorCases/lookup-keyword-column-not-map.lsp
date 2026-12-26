(require lispish.frames :as f)
(define s (f/columns :day #("mon" "mon") :fruit #("apple" "pear") :units #(1 2)))
(f/with s :name (:name :units))
