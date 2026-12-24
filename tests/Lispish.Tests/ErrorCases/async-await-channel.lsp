(define ch (chan 1))
(define-async (f) (println (await ch)))
(await (f))
