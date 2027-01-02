(defn add [(a :type Integer) (b :type Integer)] :returns Integer (+ a b))
(def total (atom 1))
(swap! total add)
