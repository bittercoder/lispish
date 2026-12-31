(defn ship [(to :type {:city String})] to)
(def mine {:city 5})
(ship mine)
