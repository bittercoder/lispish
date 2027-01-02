(defrecord C [(d :type Double)])
(defn f [(x :type Integer :accepts C)] x)
