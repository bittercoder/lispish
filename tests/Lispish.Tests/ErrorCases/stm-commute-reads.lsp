(def total (tref 0))
(def tax (tref 2))
(dosync (commute! total (fn [n] (+ n @tax))))
