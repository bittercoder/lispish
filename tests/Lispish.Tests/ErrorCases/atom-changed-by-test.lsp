(def hits (atom 1))
(defn clears [_] (reset! hits "none") true)
(defn add-up [(total :type (Atom Integer)) &key (step :type (where Integer clears "a step"))] total)
(add-up hits :step 1)
