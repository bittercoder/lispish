(defn-async g [x] (+ x "a"))
(defn-async f [] (await (g 1)))
(await (f))
