;; title: Missing values
;; description: Ask whether there is a value, or give one to use instead.
;; topic: The language
;; icon: types.svg

(def settings {:verbose false})

; A condition is true or false, so ask about nil by name
(println (some? (:port settings)))
(println (?? (:port settings) 8080) (?? (:verbose settings) true))

(if-let [verbose (:verbose settings)]
  (println "verbose is set to" verbose))
(println (any? (fn [n] (> n 2)) [1 2 3]))
