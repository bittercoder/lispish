(deftype Person {:name String})
(defn greet [(person :type (and Map Person))] (:name person))
(greet {:name "Ada" :nmae "Grace"})
