(defconstraint c :on Integer [] :check (fn [v] false) :error (fn [v] 1))
(defn f [(x :type (Integer :c))] x)
(f 1)
