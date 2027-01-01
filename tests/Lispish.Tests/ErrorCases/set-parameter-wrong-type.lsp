(defn clear [(count :type Integer)]
  (set! count nil)
  count)
(clear 3)
