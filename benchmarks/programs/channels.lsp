; A producer and a consumer on an unbuffered channel, so that each value is a suspension on each side.
(define-async (produce ch n)
  (dotimes (i n)
    (>! ch i))
  (close! ch))

(define-async (consume ch)
  (let (sum 0 v (<! ch))
    (while (not (nil? v))
      (set! sum (+ sum v))
      (set! v (<! ch)))
    sum))

(define-async (run n)
  (let (ch (chan))
    (produce ch n)
    (await (consume ch))))

(define (main) (.Result (run 10000)))
