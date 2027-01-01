; fib.lsp called from an async function. The recursion has no await, so it runs on the ordinary path.
(defn fib [(n :type Integer)] :returns Integer
  (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))

(defn-async run [] :returns Integer
  (await System.Threading.Tasks.Task:CompletedTask)
  (fib 22))

(defn main [] :returns Integer (.Result (run)))
