(defrecord C [(d :type Double)])
(defconversion [(n :type Int32)] :returns C (C (double n)))
