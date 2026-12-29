(def total (tref 0))
(dosync (commute! total (fn [n] (mutable-dict))))
