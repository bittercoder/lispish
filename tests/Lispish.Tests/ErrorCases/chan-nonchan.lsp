(defn-async f [] (<! 5))
(await (f))
