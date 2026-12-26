(module acme.sum (export total))
(defn total [numbers]
  (+ (count numbers) (first (rest numbers))))
