; What --web serves: the endpoint of lispish new web, and two that do some work, over a store of a hundred todos.
(import (System.Collections.Generic List))

(defclass Todo
  (property Id int)
  (property Title string)
  (property Done bool))

(defclass TodoStore
  (property Items List<Todo>))

(define store (new TodoStore (new List<Todo>)))
(dotimes (i 100)
  (.Add (.Items store) (new Todo i (str "todo " i) (= 0 (mod i 3)))))
(service TodoStore store)

(define (greeting who)
  (str "Hello, " who "!"))

(define (find-todo store id)
  (first (filter (lambda (todo) (= (.Id todo) id)) (.Items store))))

(defendpoints BenchEndpoints
  (get "/hello/{name}" ((name string)) string
    (greeting name))

  (get "/todos/{id}" ((id int) (store TodoStore)) Todo
    (find-todo store id))

  (get "/summary" ((store TodoStore)) string
    (let (items (.Items store)
          done (filter (lambda (todo) (.Done todo)) items))
      (str (count done) " of " (.Count items) ": "
           (join ", " (map (lambda (todo) (.Title todo)) (take 10 done)))))))
