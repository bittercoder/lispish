(defrecord C [(d :type Double)])
(defconversion [(c :type C)] :returns Double (:d c))
(defconversion :explicit [(c :type C)] :returns Double 0.0)
