(defmeta route [(path :type String)] :on #{:function})
(defn get-order (:meta (route (str "/" 1))) [] 1)
