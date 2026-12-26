; Processes that each take messages in a receive loop, and are asked for what they counted.
(defn-async counter [n]
  (receive
    (list :add k) (await (counter (+ n k)))
    (list :done from) (send from n)))

(defn-async run [processes messages]
  (let [me (self) pids (apply list (map (fn [i] (spawn counter 0)) (range processes))) sum 0]
    (dotimes [m messages]
      (doseq [p pids] (send p (list :add 1))))
    (doseq [p pids] (send p (list :done me)))
    (dotimes [i processes]
      (set! sum (+ sum (receive n n))))
    sum))

; The one who asks has to be a process too, so it is spawned, and main waits for what it puts on a channel.
(defn main []
  (let [result (chan 1)]
    (spawn (fn-async [] (>! result (await (run 100 100)))))
    (<!! result)))
