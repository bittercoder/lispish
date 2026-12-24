(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear" "apple") :units #(3 1 2) :kind #("a" "b" "a")))
(f/bar #({:fruit "apple"} {:units 3}) :x :fruit :y :units)
