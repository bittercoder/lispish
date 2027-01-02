; An await that really suspends, in each turn of a loop.
(defn-async run [(n :type Integer)] :returns Integer
  (let [i 0]
    (while (< i n)
      (await (System.Threading.Tasks.Task:Run (cast System.Action (fn [] nil))))
      (set! i (+ i 1)))
    (expect Integer i)))

(defn main [] :returns Integer (.Result (run 10000)))
