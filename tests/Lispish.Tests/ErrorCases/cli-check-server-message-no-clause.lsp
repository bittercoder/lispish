(defserver counter
  (init [start] start)
  (call :get n (reply n n))
  (tell :reset n (noreply 0)))

(defn restart [(c :type (Pid counter))] :returns Any
  (tell c :rest))
