(define ch (chan 1))
(define-async (f) (>! ch nil))
(await (f))
