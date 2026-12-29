;; title: Macros
;; description: Write code that writes code, and see what it expands to.
;; topic: The language
;; icon: macros.svg

; A macro gets the code, not the values, and returns new code
(defmacro my-unless [test & body]
  `(if ~test nil (do ~@body)))

(my-unless (> 1 2) (println "one is not more than two"))
(macroexpand-1 '(my-unless ready (wait) (retry)))

; A name ending in # is fresh, so it can't clash with yours
(defmacro twice [expression]
  `(let [value# ~expression]
     (+ value# value#)))

(twice (do (println "worked out once") 21))
