(def total (tref 0))
(dosync (swap! total 5))
