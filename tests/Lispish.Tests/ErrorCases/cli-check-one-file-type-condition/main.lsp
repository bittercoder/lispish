(defrecord Order [(note :type String)])

(defn show [(orders :type (List Order))]
  (let [order (first orders)]
    (when (some? order)
      (if (:note order) (println "noted")))))
