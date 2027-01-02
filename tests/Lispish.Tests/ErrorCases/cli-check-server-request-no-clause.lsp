(defserver counter
  (init [start] start)
  (call :get n (reply n n)))

(defn-async show [(c :type (Pid counter))]
  (println (await (call c :reset))))
