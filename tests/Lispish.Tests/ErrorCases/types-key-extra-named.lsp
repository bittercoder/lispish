(defn ship [&key (to {:city "Leeds"} :type {:city String})] to)
(ship :to {:city "Leeds" :zip "LS1"})
