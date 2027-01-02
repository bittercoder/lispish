(deftype Id (or Integer String))
(defn f [(x :type Any :rejects Id)] x)
