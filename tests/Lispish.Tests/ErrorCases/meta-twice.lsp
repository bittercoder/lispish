(defmeta route [(path :type String)] :on #{:function})
(defn get-order (:meta (route "/a") (route "/b")) [] 1)
