(loop [i 0]
  (dosync (recur (inc i))))
