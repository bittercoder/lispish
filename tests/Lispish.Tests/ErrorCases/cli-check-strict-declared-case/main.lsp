(language :types :strict)
(defunion Shape (circle (r :type Integer)) (dot))
(defn round [(s :type Shape)] :returns circle
  s)
