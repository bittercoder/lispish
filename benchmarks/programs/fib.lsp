; Function calls, comparisons and integer arithmetic. fib-async.lsp is the same program as async functions.
(define (fib n)
  (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))

(define (main) (fib 22))
