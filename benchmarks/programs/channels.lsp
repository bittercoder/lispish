; A producer and a consumer on an unbuffered channel, so that each value is a suspension on each side.
(defn-async produce [(ch :type Chan) (n :type Integer)]
  (dotimes [i n]
    (>! ch i))
  (close! ch))

(defn-async consume [(ch :type Chan)] :returns Integer
  (let [sum 0 v (<! ch)]
    (while (not (nil? v))
      (set! sum (+ sum (expect Integer v)))
      (set! v (<! ch)))
    (expect Integer sum)))

(defn-async run [(n :type Integer)] :returns Integer
  (let [ch (chan)]
    (produce ch n)
    (await (consume ch))))

(defn main [] :returns Integer (.Result (run 10000)))
