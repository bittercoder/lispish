(require lispish.frames :as f)
(define s (f/columns :day #("mon" "mon") :fruit #("apple" "apple") :units #(1 2)))
(f/pivot-wider s :names-from :fruity :values-from :units)
