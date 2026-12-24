(define ch (chan))
(define f (lambda () (<! ch)))
(f)
