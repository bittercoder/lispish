(defserver counter (init (s) s) (call :get n n))
(define c (spawn counter 0))
(define-async (go-) (println (await (call c :get))))
(await (go-))
