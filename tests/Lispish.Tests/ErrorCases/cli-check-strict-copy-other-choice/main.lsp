(defn greet [(name :type String)] :returns String (str "Hello, " name))
(defn label [(id :type (or String Integer))] :returns String (let [shown id] (greet shown)))
