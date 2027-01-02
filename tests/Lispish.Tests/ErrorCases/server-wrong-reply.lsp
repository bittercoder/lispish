(defserver counter (init [] "none") (call :get n :returns Integer (reply n n)))
(spawn (fn-async []
         (try (await (call (spawn counter) :get))
           (catch System.Exception _ nil))))
(<! (timeout 200))
