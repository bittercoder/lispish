(defprotocol Show (show [x] :returns String))
(defn print-one [(x :type Show)] (show x))
(print-one "a")
