(def total (tref 0))
(dosync :isolaton :snapshot
  (swap! total inc))
