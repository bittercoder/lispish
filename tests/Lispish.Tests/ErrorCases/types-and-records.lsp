(defrecord cat [])
(defrecord dog [])
(defn f [(x :type (and cat dog))] x)
