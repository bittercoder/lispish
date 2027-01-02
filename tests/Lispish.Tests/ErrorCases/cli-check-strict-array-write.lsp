(language :types :strict)
(defn f [(a :type (Array Integer))] :returns nil (.SetValue a "x" 0) nil)
