(defn f [(n :type Integer :accepts (:type String :converter (fn [s] (/ 1 0))))] n)
(f "a")
