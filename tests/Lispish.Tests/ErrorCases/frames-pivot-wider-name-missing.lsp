(require lispish.frames :as f)
(define s (f/columns :day #("mon" "mon") :fruit #("apple" "apple") :units #(1 2)))
(f/pivot-wider (f/columns :k #(nil) :v #(1)) :names-from :k :values-from :v)
