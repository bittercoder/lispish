(defn next-id [] :returns (or String Integer) 1)
(defn greet [(name :type String)] :returns String (str "Hello, " name))
(defn label [] :returns String (greet (next-id)))
