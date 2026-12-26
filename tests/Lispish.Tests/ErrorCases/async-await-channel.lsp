(def ch (chan 1))
(>! ch 1)
(defn-async f [] (println (await ch)))
(await (f))
