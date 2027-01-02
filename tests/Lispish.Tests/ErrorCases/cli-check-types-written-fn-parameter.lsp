(defn twice [(f :type (fn [Integer] Integer))] :returns Integer
  (expect Integer (f (f 1))))

(twice (fn [(s :type String)] 1))
