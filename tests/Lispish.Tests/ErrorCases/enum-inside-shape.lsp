(defenum Size :small :large)
(deftype Order {:size Size})
(defn show [(o :type Order)] o)

(def order {:size :huge})
(show order)
