(defrecord Order [(note :type String)])

(defn noted [(orders :type (List Order))]
  (filter :note orders))
