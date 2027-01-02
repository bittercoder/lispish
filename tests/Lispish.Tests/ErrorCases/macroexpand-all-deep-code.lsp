(macroexpand-all (reduce (fn [acc i] (list 'list acc)) (list 'list 1) (range 20000)))
