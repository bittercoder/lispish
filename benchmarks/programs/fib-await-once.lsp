; fib.lsp called from an async function. The recursion has no await, so it runs on the ordinary path.
(define (fib n)
  (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))

(define-async (run)
  (await System.Threading.Tasks.Task:CompletedTask)
  (fib 22))

(define (main) (.Result (run)))
