(def total (tref 0))
(def count (tref 0))
(dosync (commute! total (fn [n] (reset! count n) (inc n))))
