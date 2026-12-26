(defn-async f [] (await 5))
(println (await (f)))
