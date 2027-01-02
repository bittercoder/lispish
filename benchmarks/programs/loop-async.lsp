; loop.lsp inside an async function, with an await of a complete task in each turn.
(defn-async run [(n :type Integer)] :returns Integer
  (let [total 0 i 0]
    (while (< i n)
      (let [x (* i 3) y (+ i 1)]
        (set! total (+ total (- x y))))
      (await System.Threading.Tasks.Task:CompletedTask)
      (set! i (+ i 1)))
    (expect Integer total)))

(defn main [] :returns Integer (.Result (run 100000)))
