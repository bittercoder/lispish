(defn run [(step :type (fn [&key {:size Integer}] Any))] :returns Any
  (step :size "big"))

(run (fn [&key size] size))
