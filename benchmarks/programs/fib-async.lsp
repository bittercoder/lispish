; fib.lsp with every function async and every call awaited. Nothing suspends: each task is complete when awaited.
(define-async (fib n)
  (if (< n 2) n (+ (await (fib (- n 1))) (await (fib (- n 2))))))

(define (main) (.Result (fib 22)))
