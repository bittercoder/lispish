(defn save [(xs :type (List Integer))] :returns Integer (count xs))
(save (map inc (list 1 2 3)))
