(defn apply-once [(step :type (fn [Integer] Integer))] :returns Integer
  (step 1 2))

(apply-once +)
