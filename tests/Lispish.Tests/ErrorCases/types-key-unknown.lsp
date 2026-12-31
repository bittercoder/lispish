(deftype Address {:street String :city String})
(defn ship [(to :type Address)] to)
(ship {:stret "1 High Street" :city "Leeds"})
