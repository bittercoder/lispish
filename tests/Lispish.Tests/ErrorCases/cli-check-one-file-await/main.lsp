(define (wait-a-while)
  (await (Task:Delay 10)))

(define (drain ch)
  (<! ch))
