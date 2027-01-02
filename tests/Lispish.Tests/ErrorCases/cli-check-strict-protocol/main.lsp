(language :types :strict)
(defprotocol Show (show [x] :returns String))
(defn print-one [(x :type Show)] :returns Any (show x))
(println (print-one "a"))
