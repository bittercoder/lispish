; Calls into .NET: a StringBuilder, a generic list, string methods, a static method and a lambda as a delegate.
(import (System.Collections.Generic List))

(defn run [n]
  (let [sb (new System.Text.StringBuilder) xs (new List<int>)]
    (dotimes [i n]
      (.Append sb (.ToString i))
      (.Add xs (System.Math:Max i 10)))
    (list (.Length sb) (.Count xs) (.Count (.Where xs (fn [x] (> x 100)))) (.Length (.ToUpper (.ToString sb))))))

(defn main [] (run 5000))
