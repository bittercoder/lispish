(language :types :loose)
(defn greet [(f :type (fn [Integer] String))] (f 1))
(defn join [a b] "x")
(greet join)
