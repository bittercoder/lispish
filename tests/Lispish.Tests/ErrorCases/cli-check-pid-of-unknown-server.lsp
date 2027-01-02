(language :types :strict)

(defserver counter (init [] 0))
(defn total [(c :type (Pid counter))] :returns nil nil)
(defn pass [(c :type Pid)] :returns nil (total c))
