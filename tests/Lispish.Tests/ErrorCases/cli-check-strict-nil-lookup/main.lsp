(language :types :strict)
(defn first-name [(names :type (List String))] :returns String (first names))
