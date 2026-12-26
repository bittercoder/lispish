; What --web serves: the endpoint of lispish new web, and two that do some work, over a store of a hundred todos.
(import (System.Collections.Generic List))

(defclass Todo
  (property Id int)
  (property Title string)
  (property Done bool))

(defclass TodoStore
  (property Items List<Todo>))

(def store (new TodoStore (new List<Todo>)))
(dotimes [i 100]
  (.Add (.Items store) (new Todo i (str "todo " i) (= 0 (mod i 3)))))
(service TodoStore store)

(defn greeting [who]
  (str "Hello, " who "!"))

(defn find-todo [store id]
  (first (filter (fn [todo] (= (.Id todo) id)) (.Items store))))

(defendpoints BenchEndpoints
  (get "/hello/{name}" [(name string)] string
    (greeting name))

  (get "/todos/{id}" [(id int) (store TodoStore)] Todo
    (find-todo store id))

  (get "/summary" [(store TodoStore)] string
    (let [items (.Items store)
          done (filter (fn [todo] (.Done todo)) items)]
      (str (count done) " of " (.Count items) ": "
           (join ", " (map (fn [todo] (.Title todo)) (take 10 done)))))))
