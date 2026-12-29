(def stock (tref 1))
(loop [i 0]
  (dosync
    (or-else (recur (inc i)) @stock)))
