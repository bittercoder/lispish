(language :types :loose)
(defunion Shape (circle (r :type Integer)) (square (side :type Integer)))

(defn size [(s :type Shape)]
  (:width s))
