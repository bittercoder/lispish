(defn add-up [(total :type (Atom Integer)) &key (label (reset! total "none"))] total)
(add-up (atom 1))
