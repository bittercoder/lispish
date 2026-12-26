(def ch (chan))
(defn-async f [] (select (junk) v v))
(await (f))
