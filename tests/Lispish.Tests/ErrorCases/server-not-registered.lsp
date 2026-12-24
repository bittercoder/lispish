(define-async (ask) (println (await (call :counter :get))))
(await (ask))
