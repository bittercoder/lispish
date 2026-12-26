; A producer and a consumer on an unbuffered channel, so that each value is a suspension on each side.
(defn-async produce [ch n]
  (dotimes [i n]
    (>! ch i))
  (close! ch))

(defn-async consume [ch]
  (let [sum 0 v (<! ch)]
    (while (not (nil? v))
      (set! sum (+ sum v))
      (set! v (<! ch)))
    sum))

(defn-async run [n]
  (let [ch (chan)]
    (produce ch n)
    (await (consume ch))))

(defn main [] (.Result (run 10000)))
