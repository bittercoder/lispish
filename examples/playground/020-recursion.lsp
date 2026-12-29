;; title: Watch it recurse
;; starter: functions
;; watch: (<= n 1)

(defn factorial [n]
  (if (<= n 1)
      1
      (* n (factorial (- n 1)))))

(def answer (factorial 5))
(println "5! =" answer)
