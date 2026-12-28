(def total (tref 0))
(def attempts (atom 0))
(dosync
  (swap! total inc)
  (swap! attempts inc))
