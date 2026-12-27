(defn second-of [pair]
  (match pair
    [_ f] f))
(def act (second-of [:act (fn [n] n)]))
(act 1 2)
