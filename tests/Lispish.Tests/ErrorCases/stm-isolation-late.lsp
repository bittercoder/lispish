(def total (tref 0))
(dosync (swap! total inc)
  :isolation :snapshot)
