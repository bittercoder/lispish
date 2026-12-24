(define ch (chan))
(define-async (f) (select (junk) v v))
(await (f))
