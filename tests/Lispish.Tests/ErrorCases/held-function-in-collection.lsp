(defn run-first [(steps :type (Vector (fn [Integer] Integer)))] :returns Any
  ((first steps) 1))

(defn label [(n :type Integer)] :returns String
  (str "item " n))

(run-first [label])
