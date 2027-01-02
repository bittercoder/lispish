(defrecord C [(d :type Double)])
(defconversion [(c :type C)] :returns Double (/ 1 0))
(defn f [(x :type Double)] x)
(f (C 1.0))
