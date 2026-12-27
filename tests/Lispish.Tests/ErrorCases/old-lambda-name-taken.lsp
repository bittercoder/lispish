(defn apply-it [fn xs] (map (lambda (y) (fn y)) xs))
(apply-it inc [1])
