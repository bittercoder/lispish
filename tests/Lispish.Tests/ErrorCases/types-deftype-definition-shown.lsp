(deftype Small (Integer :min 1 :max 10))
(defn size [(n :type Small)] n)
(size 20)
