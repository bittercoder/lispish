(defclass Animal)
(defclass Dog (:extends Animal))
(defn copy [(a :type (Animal :exact))] a)
(copy (new Dog))
