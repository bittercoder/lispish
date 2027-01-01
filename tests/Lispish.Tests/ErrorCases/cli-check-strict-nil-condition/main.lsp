(language :types :strict)
(defn mark [(done :type (or Boolean nil))] :returns String (if done "x" " "))
