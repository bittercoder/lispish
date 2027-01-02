(defrecord C [(d :type Double)])
(defconversion [(c :type C)] :returns Number (:d c))
