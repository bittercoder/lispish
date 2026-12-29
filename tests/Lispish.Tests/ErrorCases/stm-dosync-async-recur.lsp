(loop [i 0]
  (await (dosync-async (recur (inc i)))))
