(defn-async count-up []
  (dosync (recur)))
(.Result (count-up))
