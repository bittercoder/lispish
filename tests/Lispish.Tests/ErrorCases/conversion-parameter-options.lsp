(defrecord C [(d :type Double)])
(defconversion [(c :type C :strict true)] :returns Double (:d c))
