(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear" "apple") :units #(3 1 2) :kind #("a" "b" "a")))
(f/bar (f/columns :n (range 0 101)) :x :n :y :n)
