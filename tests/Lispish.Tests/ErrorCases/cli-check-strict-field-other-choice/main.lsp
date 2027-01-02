(defrecord Order [(id :type (or String Integer))])
(defn greet [(name :type String)] :returns String (str "Hello, " name))
(defn label [(order :type Order)] :returns String (greet (:id order)))
