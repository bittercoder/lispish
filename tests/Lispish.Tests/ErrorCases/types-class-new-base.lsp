(defclass Animal)
(defclass Dog (:extends Animal))
(defn walk [(dog :type Dog)] dog)
(walk (new Animal))
