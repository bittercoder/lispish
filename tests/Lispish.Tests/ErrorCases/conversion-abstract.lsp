(defrecord C [(d :type Double)])
(defconversion [(s :type System.IO.Stream)] :returns C (C 1.0))
