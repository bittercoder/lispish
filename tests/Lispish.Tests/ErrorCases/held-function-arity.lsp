(defn apply-once [(step :type (fn [Integer] Integer))] :returns Integer
  (step 1))

(defn add [a b] (+ a b))

(apply-once add)
