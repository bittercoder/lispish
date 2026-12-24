(require lispish.frames :as f)
(define plan (f/lazy (f/columns :fruit #("apple" "pear") :units #(1 2))))
(f/head (f/group-by plan :fruit))
