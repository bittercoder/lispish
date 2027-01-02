(language :types :strict)
(defn word [(n :type Integer)] :returns String
  (case n 1 "one" (2 3) "few"))
