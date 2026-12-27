(def a (atom 2 :validator even?))
(reset! a 3)
