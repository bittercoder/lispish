(defconstraint c :on Integer [1] :check even? :error (fn [v] "has to be even"))
