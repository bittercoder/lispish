; An await that really suspends, in each turn of a loop.
(define-async (run n)
  (let (i 0)
    (while (< i n)
      (await (System.Threading.Tasks.Task:Run (cast System.Action (lambda () nil))))
      (set! i (+ i 1)))
    i))

(define (main) (.Result (run 10000)))
