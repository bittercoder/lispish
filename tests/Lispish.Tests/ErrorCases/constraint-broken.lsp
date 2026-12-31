(defconstraint multiple-of :on Integer [(n :type Integer)]
  :check (fn [value n] (= 0 (mod value n)))
  :error (fn [value n] (str "has to be a multiple of " n)))
(defn f [(x :type (Integer :multiple-of 6))] x)
(f 8)
