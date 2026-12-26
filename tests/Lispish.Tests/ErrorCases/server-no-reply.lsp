(defserver counter (init [s] s) (call :get n n))
(def c (spawn counter 0))
(defn-async go- [] (println (await (call c :get))))
(await (go-))
