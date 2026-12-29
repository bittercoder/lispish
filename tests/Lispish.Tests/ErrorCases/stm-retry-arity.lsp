(def stock (tref 0))
(dosync
  (when (= @stock 0) (retry stock)))
