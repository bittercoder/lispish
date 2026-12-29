;; title: Say hello
;; starter: lists
;; watch: (count friends)

(def friends ["Ada" "Grace" "Alan"])

(defn greet [name]
  (str "Hello, " name "!"))

(doseq [f friends]
  (println (greet f)))

(map count friends)
