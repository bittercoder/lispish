(def total (tref 0))
(dosync :isolation :snapshot
  (dosync :isolation :serializable
    (swap! total inc)))
