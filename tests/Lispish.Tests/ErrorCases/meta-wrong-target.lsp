(defmeta route [(path :type String)] :on #{:function})
(def port (:meta (route "/o")) 80)
