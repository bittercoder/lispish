(defn total [(price :type (fn [Integer] Integer))] :returns Integer
  (price 2 3))
