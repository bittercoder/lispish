(defrecord C [(d :type Double)])
(defconversion [(c :type C)] :returns (or Double nil) (:d c))
