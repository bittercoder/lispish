(def d (mutable-dict))
(defn f [(x :type (MutableDictionary String (Vector Integer)))] x)
(f d)
(put! d "k" [1 "x"])
