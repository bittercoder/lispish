;; title: Converted arguments
;; description: Say which arguments a parameter takes, and what it converts.
;; topic: Types
;; icon: types.svg

(defn half [(n :type Double)] (/ n 2.0))
(println (half 3))
(defn wait [(seconds :type Double :strict true
                     :accepts (:type String :converter (fn [s] (System.Double:Parse s))))]
  seconds)
(println (wait "2.5"))
(defrecord Cm [(n :type Double)])
(defconversion [(c :type Cm)] :returns Double (/ (:n c) 100.0))
(println (half (Cm 300.0)))
(try (wait (expect Any 2)) (catch System.Exception e (println (.Message e))))
