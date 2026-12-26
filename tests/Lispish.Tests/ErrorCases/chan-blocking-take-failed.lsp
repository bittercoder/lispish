(define ch (chan))
(close! ch "the source was lost")
(<!! ch)
