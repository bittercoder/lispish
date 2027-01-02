(language :types :strict)
(defn size [(s :type String)] :returns Integer
  (match s (Integer i) i _ 0))
