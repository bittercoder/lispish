(defn total [(d :type (MutableDictionary String Number))] :returns Any d)
(defn pass [(scores :type (MutableDictionary String Integer))] :returns Any (total scores))
