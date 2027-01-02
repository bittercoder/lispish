(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn f [(x :type Number)] :returns Number
  (half x))
