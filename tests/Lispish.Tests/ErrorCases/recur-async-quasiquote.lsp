(defn-async f [n] `(next ~(recur (inc n))))
(await (f 0))
