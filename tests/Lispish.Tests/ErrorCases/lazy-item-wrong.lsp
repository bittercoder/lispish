(defn total [(prices :type (Seq Integer))]
  (reduce + 0 prices))

(total (map (fn [p] (if (= p 2) "two" p)) (list 1 2 3)))
