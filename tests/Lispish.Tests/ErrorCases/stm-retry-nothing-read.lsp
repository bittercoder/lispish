(def stock (tref 0))
(defn take-one []
  (dosync
    (retry)
    (swap! stock dec)))
(take-one)
