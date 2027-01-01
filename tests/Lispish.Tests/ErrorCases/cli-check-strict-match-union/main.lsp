(language :types :strict)
(defunion Shape (Circle r) (Square s))
(defn round? [shape] :returns Boolean
  (match shape (Circle r) true))
