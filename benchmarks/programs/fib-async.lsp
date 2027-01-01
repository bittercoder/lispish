; fib.lsp with every function async and every call awaited. Nothing suspends: each task is complete when awaited.
(defn-async fib [(n :type Integer)] :returns Integer
  (if (< n 2) n (+ (expect Integer (await (fib (- n 1)))) (expect Integer (await (fib (- n 2)))))))

(defn main [] :returns Integer (.Result (fib 22)))
