(defmeta route [(path :type String)] :on #{:function})
(defn get-order (:meta (rout "/o")) [] 1)
