(language :types :strict)
(defn first-a [(words :type System.Collections.Generic.List<System.String>)] :returns Any
  (.Find words (fn [word] (.IndexOf word "a"))))
