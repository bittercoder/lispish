(deftype Meters :distinct Double)
(deftype Feet :distinct Double)
(defn climb [(height :type Meters)] (:value height))
(climb (Feet 5.0))
