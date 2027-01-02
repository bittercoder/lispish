; Processes that each take messages in a receive loop, and are asked for what they counted.
(defn-async counter [(n :type Integer)] :returns nil
  (receive
    (list :add k) (await (counter (+ n (expect Integer k))))
    (list :done from) (do (send (expect Pid from) n) nil)))

(defn-async run [(processes :type Integer) (messages :type Integer)] :returns Integer
  (let [me (self) pids (vec (map (fn [(i :type Integer)] :returns Pid (spawn counter 0)) (range processes))) sum 0]
    (dotimes [m messages]
      (doseq [p pids] (send p (list :add 1))))
    (doseq [p pids] (send p (list :done me)))
    (dotimes [i processes]
      (set! sum (+ sum (expect Integer (receive n n)))))
    (expect Integer sum)))

; The one who asks has to be a process too, so it is spawned, and main waits for what it puts on a channel.
(defn main [] :returns Integer
  (let [result (chan 1)]
    (spawn (fn-async [] (>! result (await (run 100 100)))))
    (expect Integer (<!! result))))
