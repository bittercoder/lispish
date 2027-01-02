(defn f [(visits :type (MutableDictionary String Integer))] :returns Any
  (put! visits "Ada" "once"))
(f (mutable-dict (String Integer)))
