;; title: Watch it recurse
;; starter: functions
;; watch: (<= n 1)

(defn factorial [(n :type Integer)] :returns Integer
  (if (<= n 1)
      1
      (* n (factorial (- n 1)))))

(def answer (factorial 5))
(println "5! =" answer)
