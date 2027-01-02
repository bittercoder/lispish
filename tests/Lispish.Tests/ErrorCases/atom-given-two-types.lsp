(defn add-up [(total :type (Atom Integer)) (shown :type (Atom Number))] total)
(def hits (atom 1))
(add-up hits hits)
