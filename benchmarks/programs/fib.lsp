; Function calls, comparisons and integer arithmetic. fib-async.lsp is the same program as async functions.
(defn fib [(n :type Integer)] :returns Integer
  (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))

(defn main [] :returns Integer (fib 22))
