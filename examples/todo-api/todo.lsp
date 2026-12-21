; A small todo API served by Wolverine HTTP, written in Lispish.
;
;   dotnet run --project src/Lispish.Web -- examples/todo-api/todo.lsp
;
; Set LISPISH_URLS (for example to http://localhost:5050) to serve somewhere else.
;
; then, from another terminal:
;
;   curl localhost:5000/todos
;   curl localhost:5000/todos/1
;   curl -X POST localhost:5000/todos -H 'Content-Type: application/json' -d '{"title":"ship it"}'
;   curl 'localhost:5000/search?q=milk&limit=5'
;   curl localhost:5000/whoami -H 'X-Agent: curl'
;   curl -X DELETE localhost:5000/todos/1
;
; This file needs the lispish-web host, which brings ASP.NET Core. Programs that don't serve HTTP run on the plain
; lispish host, which needs only the .NET runtime.

; Short names for .NET types, as in Clojure: List stands for System.Collections.Generic.List, and so List<Todo> works.
(import (System.Collections.Generic List))

; ---- data: defclass makes real .NET classes, so the JSON serializer can read and write them

(defclass Todo
  (property Id int)
  (property Title string)
  (property Done bool))

(defclass NewTodo
  (property Title string))

; A service. Endpoints receive a registered service just by naming its type as a parameter.
(defclass TodoStore
  (property Items List<Todo>)
  (property Clock System.Func<System.DateTime>))

(define (next-id store) (+ 1 (.Count (.Items store))))

(define (find-todo store id)
  (first (filter (lambda (todo) (= (.Id todo) id)) (.Items store))))

; ---- services

; One TodoStore, shared by every request. (service Type) alone lets the container build it.
(define store (new TodoStore (new List<Todo>) (lambda () System.DateTime:UtcNow)))
(.Add (.Items store) (new Todo 1 "try Lispish on the web" false))
(service TodoStore store)

; ---- endpoints

(defendpoints TodoEndpoints
  (:prefix "/todos")

  ; A list of records is sent as JSON.
  (get "" ((store TodoStore)) List<Todo>
    (.Items store))

  ; {id} is read into the parameter of the same name. Returning nil is a 404.
  (get "/{id}" ((id int) (store TodoStore)) Todo
    (find-todo store id))

  ; The parameter of a class type is the JSON body. CreationResponse is a 201 with a Location header.
  (post "" ((body NewTodo) (store TodoStore)) Wolverine.Http.CreationResponse
    (let (todo (new Todo (next-id store) (.Title body) false))
      (.Add (.Items store) todo)
      (new Wolverine.Http.CreationResponse (System.String:Concat "/todos/" (.Id todo)))))

  ; A method that returns void is a 204. Attributes go first in the body.
  (delete "/{id}" ((id int) (store TodoStore)) void
    (:attributes (Tags "todos"))
    (.RemoveAll (.Items store) (lambda (todo) (= (.Id todo) id)))))

(defendpoints MiscEndpoints
  ; Parameters that are not in the route come from the query string.
  (get "/search" ((q string) (limit int)) string
    (System.String:Concat "searching for " q ", at most " limit))

  ; Attributes on a parameter: this one is read from a header.
  (get "/whoami" ((agent string (:attributes (FromHeader :Name "X-Agent")))) string
    (System.String:Concat "hello, " agent))

  ; With no return type written it is IResult, which gives the status code and body directly.
  (get "/teapot" ()
      (status 418)))

(serve :urls (or (System.Environment:GetEnvironmentVariable "LISPISH_URLS") "http://localhost:5000"))
