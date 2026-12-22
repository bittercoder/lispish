(needs channels)

; (from-writer writer [n]) makes a channel whose values are written to a ChannelWriter<T>.
(define (from-writer writer & options)
  "Makes a channel, optionally with a buffer of n, whose values are written to the ChannelWriter<T>. The writer is completed when the channel is closed."
  (let (ch (apply chan options))
    (to-writer ch writer)
    ch))
