(defn bump [(a :type (Atom Integer))] (swap! a inc))
(def hits (atom 0))
(bump hits)
(swap! hits str)
