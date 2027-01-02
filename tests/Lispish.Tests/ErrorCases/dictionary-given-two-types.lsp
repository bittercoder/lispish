(defn merge-in [(into :type (MutableDictionary String Integer)) (from :type (MutableDictionary String Number))] into)
(def scores (mutable-dict))
(merge-in scores scores)
