(defn greet [(p :type {:name String})] :returns String
  (:name p))

(defn f [(person :type {:name (Optional String)})] :returns String
  (greet person))
