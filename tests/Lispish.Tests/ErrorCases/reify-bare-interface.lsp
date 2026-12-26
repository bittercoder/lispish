(definterface IShape (Area [this] int))
(def s (reify IShape (Area [this] 1)))
