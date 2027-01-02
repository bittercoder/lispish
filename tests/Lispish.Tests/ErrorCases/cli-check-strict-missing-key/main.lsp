(def defaults {:host "localhost"})
(defn greet [(name :type String)] :returns String (str "Hello, " name))
(defn owner [] :returns String (greet (:owner defaults)))
