(defrecord C [(d :type Double)])
(defconversion [(c :type C)] :returns Double (println c) (:d c))
