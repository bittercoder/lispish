(language :types :strict)
(defn lengthen [(words :type System.Collections.Generic.List<System.String>)] :returns Any
  (.ForEach words (fn [word] (inc word))))
