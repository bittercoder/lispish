(defn-async f [] (receive (after)))
(await (f))
