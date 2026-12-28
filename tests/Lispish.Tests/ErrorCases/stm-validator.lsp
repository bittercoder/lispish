(def stock (tref 1 :validator (fn [n] (>= n 0))))
(dosync (swap! stock - 2))
