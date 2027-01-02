(defn double [(n :type Integer)] :returns Integer
  (* n 2))

(defn f [(xs :type List)] :returns Any
  (map double xs))
