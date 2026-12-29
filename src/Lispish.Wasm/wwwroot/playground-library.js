// The programs offered under "More examples", by topic. Each icon is the path of a 24 by 24 line drawing.

export const library = [
    {
        topic: 'The language',
        examples: [
            {
                id: 'pipelines', name: 'Pipelines', blurb: 'Chain calls in the order they happen with -> and ->>.',
                icon: 'M3 12h4M10 12h4M17 12h4M18 9l3 3-3 3M7 9h3v6H7zM14 9h3v6h-3z',
                code: `; Nested calls read from the inside out
(reduce + (map (fn [x] (* x x)) (filter even? (range 10))))

; ->> passes each result on as the last argument
(->> (range 10)
     (filter even?)
     (map (fn [x] (* x x)))
     (reduce +))

; -> passes it as the first
(-> "  lisp on .net  "
    (.Trim)
    (.ToUpper)
    (.Replace " " "-"))`,
            },
            {
                id: 'matching', name: 'Pattern matching', blurb: 'Take unions, records and lists apart with match.',
                icon: 'M4 4h7v7H4zM13 13h7v7h-7zM14 4h3a3 3 0 0 1 3 3v3M10 20H7a3 3 0 0 1-3-3v-3',
                code: `(defunion shape
  (circle radius)
  (rect width height))

(defn area [s]
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)))

(defn describe [s]
  (match s
    (circle r) :when (> r 5) "a big circle"
    (circle _) "a circle"
    (rect w h) :when (= w h) "a square"
    (rect _ _) "a rectangle"))

(doseq [s (list (circle 2) (circle 9) (rect 3 3) (rect 2 5))]
  (println (describe s) "with area" (area s)))

; Lists come apart too
(defn total [numbers]
  (match numbers
    (list) 0
    (list x & more) (+ x (total more))))

(total '(1 2 3 4))`,
            },
            {
                id: 'macros', name: 'Macros', blurb: 'Write code that writes code, and see what it expands to.',
                icon: 'M9 4H7a2 2 0 0 0-2 2v4l-2 2 2 2v4a2 2 0 0 0 2 2h2M15 4h2a2 2 0 0 1 2 2v4l2 2-2 2v4a2 2 0 0 1-2 2h-2M12 9v6M9 12h6',
                code: `; A function would evaluate its body before it was called. A macro gets the code.
(defmacro my-unless [test & body]
  \`(if ~test nil (do ~@body)))

(my-unless (> 1 2)
  (println "one is not more than two"))

(macroexpand-1 '(my-unless ready (wait) (retry)))

; A name ending in # is fresh, so it can't clash with yours
(defmacro twice [expression]
  \`(let [value# ~expression]
     (+ value# value#)))

(twice (do (println "worked out once") 21))
(macroexpand-1 '(twice (* 3 7)))`,
            },
            {
                id: 'lazy', name: 'Endless sequences', blurb: 'Work with lists that never end, computed as you read them.',
                icon: 'M7 9a3 3 0 1 0 0 6c4 0 6-6 10-6a3 3 0 1 1 0 6c-4 0-6-6-10-6z',
                code: `(defn numbers-from [n]
  (lazy-seq (cons n (numbers-from (+ n 1)))))

(take 5 (numbers-from 100))

(defn prime? [n]
  (and (> n 1)
       (not (some (fn [d] (= 0 (rem n d)))
                  (take-while (fn [d] (<= (* d d) n)) (numbers-from 2))))))

; Only as much is worked out as you take
(def primes (filter prime? (numbers-from 2)))

(take 15 primes)`,
            },
            {
                id: 'errors', name: 'Helpful errors', blurb: 'Catch exceptions, and let an error message fix your typo.',
                icon: 'M12 4 2.5 20h19zM12 10v4M12 17.5v.5',
                code: `(defn parse-age [text]
  (try (int:Parse text)
    (catch System.FormatException e
      (str text " is not a number"))))

(map parse-age (list "42" "forty"))

(defn withdraw [balance amount]
  (check-arg amount (<= amount balance) "no more than the balance")
  (- balance amount))

(try (withdraw 100 130)
  (catch System.Exception e (.Message e)))

(def greeting "hello")

; A typo. Press Apply fix under the error.
(println greting)`,
            },
        ],
    },
    {
        topic: 'Data',
        examples: [
            {
                id: 'frames', name: 'Data frames', blurb: 'Filter, sort, group and summarise tabular data.',
                icon: 'M4 5h16v14H4zM4 10h16M4 14.5h16M10 5v14',
                code: `(require lispish.frames :as f)

(def sales
  (f/columns :region ["north" "south" "north" "south" "north" "south"]
             :fruit  ["apple" "apple" "pear" "pear" "fig" "fig"]
             :units  [30 12 8 21 5 17]
             :price  [0.50M 0.50M 0.75M 0.75M 0.20M 0.20M]))

; Add a column, keep the larger orders, biggest first
(-> sales
    (f/with :revenue (* :units :price))
    (f/where (> :units 5))
    (f/sort-by (desc :revenue)))

; One row for each region
(-> sales
    (f/group-by :region)
    (f/agg :orders (count)
           :units (sum :units)
           :revenue (sum (* :units :price))))`,
            },
            {
                id: 'charts', name: 'Charts', blurb: 'Draw bar and line charts from a frame. Hover to read them.',
                icon: 'M4 4v16h16M8 16v-4M12 16V8M16 16v-6',
                code: `(require lispish.frames :as f)

(def stock (f/columns :fruit ["apple" "pear" "fig" "plum"]
                      :units [30 12 5 18]))

(f/bar stock :x :fruit :y :units :title "Fruit in stock" :height 260)

(def months [1 2 3 4 5 6])
(def weather
  (f/columns :month (concat months months)
             :degrees [23 23 21 18 15 12   4 6 9 12 16 19]
             :city ["Auckland" "Auckland" "Auckland" "Auckland" "Auckland" "Auckland"
                    "London" "London" "London" "London" "London" "London"]))

(f/line weather :x :month :y :degrees :series :city :height 260)`,
            },
            {
                id: 'display', name: 'Draw your own values', blurb: 'Show a record as HTML, or a diagram as a picture.',
                icon: 'M4 5h16v14H4zM4 16l5-5 4 4 3-3 4 4M15.5 9.5h.01',
                code: `(defrecord swatch [name colour])

(extend swatch Displayable
  (display-bundle [s]
    {"text/plain" (swatch-name s)
     "text/html" (str "<div style='display:inline-block;color:white;"
                      "padding:12px 24px;border-radius:8px;"
                      "background:" (swatch-colour s) "'>"
                      (swatch-name s) "</div>")}))

(swatch "Coral" "#e8604c")
(swatch "Teal" "#0f8b8d")

(show-mermaid "graph LR; read --> expand --> evaluate --> print; print --> read")`,
            },
        ],
    },
    {
        topic: '.NET',
        examples: [
            {
                id: 'dotnet', name: 'Use .NET', blurb: 'Create objects, call methods, use LINQ and look inside types.',
                icon: 'M8 4v5M16 4v5M6 9h12v3a6 6 0 0 1-12 0zM12 18v3',
                code: `; Type:Member is static, .Member is called on an object
(System.Math:Max 3 7)
(.ToUpper "lispish")

(def text (doto (new System.Text.StringBuilder "a")
            (.Append "b")
            (.Append 3)))
(.ToString text)

(def ages (new System.Collections.Generic.SortedDictionary<string,int>))
(set! (.Item ages "Grace") 45)
(set! (.Item ages "Ada") 36)
(doseq [entry ages]
  (println (.Key entry) "is" (.Value entry)))

; LINQ works on Lispish lists
(.Sum (list 1 2 3 4))

(def birthday (new System.DateOnly 2027 3 14))
(.DayOfWeek birthday)

; Reflection lists what a type has
(reflect System.Math :match "Sqrt")`,
            },
            {
                id: 'classes', name: 'Classes', blurb: 'Define real .NET classes and interfaces in Lispish.',
                icon: 'M12 3 4 7.5v9L12 21l8-4.5v-9zM4 7.5 12 12l8-4.5M12 12v9',
                code: `(definterface IShape
  (Area [this] double)
  (property Name string get))

(defclass Square
  (:implements IShape
    (Area [this] (* (.Side this) (.Side this))))
  (property Side double)
  (property Name string (get [this] "square")))

(def square (new Square 3))
(.Area square)
(.Name square)

; A .NET method that takes an interface takes your class
(defclass ByLength
  (:implements System.Collections.Generic.IComparer<string>
    (Compare [this a b] (- (.Length a) (.Length b)))))

(def words (new System.Collections.Generic.List<string> (list "ccc" "a" "bb")))
(.Sort words (new ByLength))
(System.String:Join " " words)

; Reflection sees an ordinary .NET type
(map (fn [p] (.Name p)) (.GetProperties (.GetType square)))`,
            },
        ],
    },
    {
        topic: 'Concurrency',
        examples: [
            {
                id: 'actors', name: 'Actors', blurb: 'Keep state in a process, and talk to it with messages.',
                icon: 'M9 8a3 3 0 1 0 6 0 3 3 0 1 0-6 0M5 20a7 7 0 0 1 14 0M18 4l3 3-3 3M6 4 3 7l3 3',
                code: `; A server owns its state, and handles one message at a time
(defserver account
  (init [balance] balance)
  (call :balance n (reply n n))
  (call (list :withdraw amount) n :when (> amount n) (reply :refused n))
  (call (list :withdraw amount) n (reply :ok (- n amount)))
  (tell (list :deposit amount) n (noreply (+ n amount))))

(def bank (spawn account 100))

(def customer
  (spawn (fn-async []
           (tell bank (list :deposit 50))
           (println "withdraw 500:" (await (call bank (list :withdraw 500))))
           (println "withdraw 20:" (await (call bank (list :withdraw 20))))
           (println "balance:" (await (call bank :balance))))))

(await (wait-exit customer))`,
            },
            {
                id: 'supervisors', name: 'Let it crash', blurb: 'A supervisor restarts a process that fails.',
                icon: 'M20 12a8 8 0 1 1-2.5-5.8M20 3v4h-4M12 8v4l3 2',
                code: `(defserver counter
  (init [start] start)
  (call :get n (reply n n))
  (tell :bump n (noreply (+ n 1)))
  (tell :break n (throw (new System.Exception "broken"))))

(def boss (spawn supervisor :one-for-one (list (child :c counter 0))))

; The process the supervisor is looking after now
(defn-async current []
  (second (first (await (call boss :which-children)))))

(def first-counter (await (current)))
(tell first-counter :bump)
(await (call first-counter :get))

; It crashes, and the supervisor starts a fresh one
(tell first-counter :break)
(<! (timeout 100))

(def second-counter (await (current)))
(await (call second-counter :get))
(exit boss :shutdown)`,
            },
            {
                id: 'channels', name: 'Channels', blurb: 'Share work between tasks, and wait on several at once.',
                icon: 'M3 8h14M13 4l4 4-4 4M21 16H7M11 12l-4 4 4 4',
                code: `(def jobs (chan 10))
(def results (chan 10))

(defn-async worker [name]
  (doseq-chan [n jobs]
    (<! (timeout (* n 20)))
    (>! results (str name " squared " n " to get " (* n n)))))

(worker "Ada")
(worker "Alan")

(onto-chan! jobs (list 3 1 4 2))

(dotimes [i 4]
  (println (<! results)))

; select takes whichever is ready first
(select ((<! results) r r)
        ((timeout 50) _ "nothing more is coming"))`,
            },
            {
                id: 'transactions', name: 'Transactions', blurb: 'Change several values together, or not at all.',
                icon: 'M7 7h12l-3-3M17 17H5l3 3M5 13V7M19 11v6',
                code: `(def checking (tref 100 :validator (fn [n] (>= n 0))))
(def savings (tref 0))

(defn transfer [amount]
  (dosync
    (swap! savings + amount)
    (swap! checking - amount)))

(transfer 30)
(list @checking @savings)

; Not enough money, so neither value changes
(try (transfer 500)
  (catch System.Exception e (println "refused:" (.Message e))))

(list @checking @savings)`,
            },
        ],
    },
];
