(def stock (tref 1 :validator (fn [n] (if (> n 0) true (retry)))))
(dosync (swap! stock dec))
