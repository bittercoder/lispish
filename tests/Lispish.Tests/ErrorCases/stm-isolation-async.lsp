(def total (tref 0))
(await (dosync-async :isolation :none
  (swap! total inc)))
