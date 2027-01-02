(needs channels)

; (from-writer writer [n]) makes a channel whose values are written to a ChannelWriter<T>.
(defn from-writer
  "Makes a channel, optionally with a buffer of n, whose values are written to the ChannelWriter<T>. The writer is completed when the channel is closed."
  [writer & options]
  (let [ch (apply chan options)]
    (to-writer ch (expect Object writer))
    ch))
