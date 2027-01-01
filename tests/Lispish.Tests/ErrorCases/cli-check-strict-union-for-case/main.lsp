(language :types :strict)
(defunion shape (circle radius) (rect width height))
(defn width-of [(c :type circle)] :returns Any (:radius c))
(defn f [(s :type shape)] :returns Any (width-of s))
