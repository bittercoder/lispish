(await (ch/into [] (ch/mapcat (fn [x] x) (to-chan '(1)))))
