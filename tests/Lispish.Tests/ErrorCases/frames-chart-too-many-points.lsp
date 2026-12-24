(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear" "apple") :units #(3 1 2) :kind #("a" "b" "a")))
(f/scatter (f/columns :n (range 0 5001)) :x :n :y :n)
