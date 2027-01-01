(language :types :strict)
(defn print-label [(text :type String)] :returns nil (println text))
(defn show [(label :type (or String nil))] :returns nil (print-label label))
