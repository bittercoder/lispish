(def ch (chan 1))
(defn-async f [] (>! ch nil))
(await (f))
