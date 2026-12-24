(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear" "apple") :units #(3 1 2) :kind #("a" "b" "a")))
(f/line (f/columns :n (range 0 9) :s (range 0 9)) :x :n :y :n :series :s)
