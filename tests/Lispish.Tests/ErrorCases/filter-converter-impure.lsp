(defn f [(n :type Integer :accepts (:type String :converter (fn [s] (println s))))] n)
