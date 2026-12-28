// The programs the Playground starts with. Each is written to be worth stepping through.

export const samples = [
    {
        id: 'hello', name: 'Say hello', blurb: 'lists', watches: ['(count friends)'],
        code: `(def friends ["Ada" "Grace" "Alan"])

(defn greet [name]
  (str "Hello, " name "!"))

(doseq [f friends]
  (println (greet f)))

(map count friends)`,
    },
    {
        id: 'recursion', name: 'Watch it recurse', blurb: 'functions', watches: ['(<= n 1)'],
        code: `(defn factorial [n]
  (if (<= n 1)
      1
      (* n (factorial (- n 1)))))

(def answer (factorial 5))
(println "5! =" answer)`,
    },
    {
        id: 'flow', name: 'Build a pipeline', blurb: 'flows', watches: ['item'],
        code: `(flow fruit
  (words (flow/source (list "fig" "banana" "kiwi" "cherry")))
  (shout (flow/map (fn [w] (.ToUpper w))) :in words)
  (long  (flow/filter (fn [w] (> (count w) 3))) :in shout)
  (show  (flow/sink println) :in long))

(await (flow/wait (flow/start fruit)))`,
    },
];
