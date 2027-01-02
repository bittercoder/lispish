(defrecord C [(d :type Double)])
(defconversion [(c :type C)] Double (:d c))
