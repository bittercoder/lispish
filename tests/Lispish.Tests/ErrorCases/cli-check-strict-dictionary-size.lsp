(language :types :strict)
(defn whole [(d :type (MutableDictionary String Integer))] :returns Any d)
(defn pass [(sizes :type (MutableDictionary String Int32))] :returns Any (whole sizes))
