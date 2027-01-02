(language :types :strict)
(defn word [(n :type Integer)] :returns String
  (match n 1 "one"))
