(require lispish.frames :as f)
(define s (f/columns :day #("mon" "mon") :fruit #("apple" "pear") :units #(1 2)))
(f/pivot-wider s :names-from :fruit :values-from :units :combine {1 2})
