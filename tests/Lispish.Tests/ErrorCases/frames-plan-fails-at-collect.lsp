(require lispish.frames :as f)
(define plan (f/lazy (f/columns :fruit #("apple" "pear") :units #(1 2))))
(define slow (f/where plan (> :fruit 1)))
(f/collect slow)
