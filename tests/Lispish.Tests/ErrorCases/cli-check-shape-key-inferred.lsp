(deftype Person {:age Integer})
(defn greet [(person :type Person)] person)
(def row {:age "forty"})
(greet row)
