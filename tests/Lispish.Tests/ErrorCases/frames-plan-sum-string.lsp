(require lispish.frames :as f)
(define plan (f/lazy (f/columns :fruit #("apple" "pear") :units #(1 2))))
(f/agg plan :x (sum :fruit))
