(defrecord C [(d :type Double)])
(defconversion [([a b] :type C)] :returns Double 1.0)
