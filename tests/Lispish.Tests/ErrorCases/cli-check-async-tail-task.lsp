(defn-async count-down [(n :type Integer)] :returns Integer
  (if (= n 0)
    0
    (count-down (- n 1))))

(await (count-down 3))
