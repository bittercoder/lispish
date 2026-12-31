(deftype Address {:street String :city String})
(defn ship [(to :type Address)] to)
(ship {:street "1 High Street" :city 5})
