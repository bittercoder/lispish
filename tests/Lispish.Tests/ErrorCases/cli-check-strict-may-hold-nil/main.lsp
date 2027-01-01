(language :types :strict)
(defn join-all [(words :type (List String))] :returns String (apply str words))
(defn show [(labels :type (List (or String nil)))] :returns String (join-all labels))
