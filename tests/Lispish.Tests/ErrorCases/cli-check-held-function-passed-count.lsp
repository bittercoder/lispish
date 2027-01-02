(defn total [(price :type (fn [Integer Integer] Integer))] :returns Integer
  (count (map price [1 2])))
