(def total (tref 0))
(dosync
  (dosync-async (swap! total inc)))
