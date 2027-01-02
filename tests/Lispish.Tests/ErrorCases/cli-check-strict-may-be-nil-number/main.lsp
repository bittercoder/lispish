(defn whole [(n :type Integer)] :returns Integer n)
(defn total [(prices :type (List Number))] :returns Integer
  (whole (reduce + prices)))
