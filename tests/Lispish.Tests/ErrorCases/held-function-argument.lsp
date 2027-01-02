(defn apply-once [(step :type (fn [Integer] Integer))] :returns Integer
  (step "a"))

(apply-once inc)
