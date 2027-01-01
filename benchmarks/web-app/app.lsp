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

(defn greeting [(who :type String)] :returns String
  (str "Hello, " who "!"))

(defn find-todo [(store :type TodoStore) (id :type Integer)] :returns (or Todo nil)
  (first (filter (fn [(todo :type Todo)] (= (.Id todo) id)) (.Items store))))

(defendpoints BenchEndpoints
  (get "/hello/{name}" [(name string)] string
    (greeting (expect String name)))

  (get "/todos/{id}" [(id int) (store TodoStore)] Todo
    (find-todo store (expect Integer id)))

  (get "/summary" [(store TodoStore)] string
    (let [items (expect (Seq Todo) (.Items store))
          done (filter (fn [(todo :type Todo)] (.Done todo)) items)]
      (str (count done) " of " (.Count items) ": "
           (join ", " (map (fn [(todo :type Todo)] (.Title todo)) (take 10 done)))))))
