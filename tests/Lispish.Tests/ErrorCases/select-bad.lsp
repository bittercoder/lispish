(define ch (chan))
(define-async (f) (select (<! ch) v v))
(await (f))
