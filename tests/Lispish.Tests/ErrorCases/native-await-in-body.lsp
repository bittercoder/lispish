(defn-async pause []
  (delay-async 1))
(defn-async wait-each []
  (for-range [i 0 3]
    (await (pause))))
(await (wait-each))
