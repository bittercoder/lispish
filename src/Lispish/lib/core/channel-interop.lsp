(needs channels)

; (from-writer writer [n]) makes a channel whose values are written to a ChannelWriter<T>.
(defn from-writer
  "Makes a channel, optionally with a buffer of n, whose values are written to the ChannelWriter<T>. The writer is completed when the channel is closed."
  [writer & options]
  (check-arg writer (some? writer) "a ChannelWriter" :hint "Pass the Writer of a channel that .NET made.")
  (let [ch (apply chan options)]
    (to-writer ch (%assume Object writer))
    ch))
