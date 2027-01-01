(deftype Person {:age Integer})
(deftype Row {:age String})
(defn greet [(person :type Person)] person)
(defn load [(row :type Row)] (greet row))
