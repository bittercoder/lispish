(defn only [(s :type System.IO.Stream :filter [:exact :converted])] s)
(only (new System.IO.MemoryStream))
