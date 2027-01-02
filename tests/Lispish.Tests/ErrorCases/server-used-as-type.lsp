(defserver counter (init [] 0))
(defn total [(c :type counter)] c)
