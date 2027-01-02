(defserver counter (init [] 0))
(defserver logger (init [] 0))
(defn total [(c :type (Pid counter))] c)
(total (spawn logger))
