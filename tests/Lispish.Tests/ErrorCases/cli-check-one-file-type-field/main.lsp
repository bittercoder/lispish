(defrecord Order [(total :type Decimal)])

(defn totals [(orders :type (List Order))]
  (map :totl orders))
