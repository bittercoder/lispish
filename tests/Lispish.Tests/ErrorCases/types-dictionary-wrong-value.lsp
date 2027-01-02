(defn f [(d :type (MutableDictionary String Integer))]
  (count d))
(f (mutable-dict ("a" "ten")))
