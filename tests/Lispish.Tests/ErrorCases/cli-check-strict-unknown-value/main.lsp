(language :types :strict)
(def order (mutable-dict (:size "3")))
(defn box [(size :type Integer)] :returns Integer size)
(box (:size order))
