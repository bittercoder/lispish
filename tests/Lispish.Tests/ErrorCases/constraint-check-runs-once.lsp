(defconstraint even-number :on Integer [] :check (fn [n] (println "checking") (= 0 (mod n 2))))
(defn halve [(n :type (Integer :even-number))] (/ n 2))
(halve 3)
