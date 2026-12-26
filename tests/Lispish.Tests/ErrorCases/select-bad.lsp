(def ch (chan))
(defn-async f [] (select (<! ch) v v))
(await (f))
