(language :types :strict)
(def order {:size "3"})
(defn box [(size :type Integer)] :returns Integer size)
(box (:size order))
