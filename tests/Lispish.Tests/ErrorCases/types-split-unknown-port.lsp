(def ports (ch/split (fn [x] :even) :ports [:even :odd] (to-chan (list 1))))
(close! (get ports :evne))
