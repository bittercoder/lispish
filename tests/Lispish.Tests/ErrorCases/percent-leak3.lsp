(defn-async f [] (>! 5 1))
(await (f))
