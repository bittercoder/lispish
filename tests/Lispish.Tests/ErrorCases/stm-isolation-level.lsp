(def total (tref 0))
(dosync :isolation :snapshots
  (swap! total inc))
