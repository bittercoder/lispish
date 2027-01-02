(language :types :strict)

(defserver counter
  (init [] 0)
  (call :get n (reply :ok n)))
(defn show [(k :type Keyword)] :returns nil nil)
(defn-async main [(c :type (Pid counter))] :returns nil
  (show (await (call c :get))))
