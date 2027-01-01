(defrecord Order [(ship-to :type {:city String})])
(def town 42)
(Order {:city town})
