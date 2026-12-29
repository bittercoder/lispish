(def stock (tref 1))
(dosync
  (or-else (swap! stock dec)))
