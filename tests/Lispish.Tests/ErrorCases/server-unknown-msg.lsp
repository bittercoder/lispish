(defserver counter (init [s] s) (call :get n (reply n n)))
(def c (spawn counter 0))
(defn-async go- [] (println (await (call c :gett))))
(await (go-))
