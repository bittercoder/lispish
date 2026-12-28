(def seen (tref 0))
(def stock (tref 1 :validator (fn [n] (when (> n 1) (reset! seen n)) true)))
(dosync (swap! stock inc))
