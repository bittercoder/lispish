(defunion Shape (dot) (square side))

(defn f [x] :returns Any (cast Shape x))
