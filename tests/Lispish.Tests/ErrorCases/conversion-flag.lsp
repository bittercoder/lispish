(defrecord C [(d :type Double)])
(defconversion :implicit [(c :type C)] :returns Double (:d c))
