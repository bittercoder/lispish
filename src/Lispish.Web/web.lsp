; The forms that only a web host has. They are evaluated when a web evaluator is made, so a program run by the plain
; lispish host, which has no ASP.NET Core, does not see them.
;
; Endpoints are .NET classes (see defclass) whose methods carry Wolverine's attributes, so everything Wolverine does
; with a method applies: route values, query strings, headers, JSON bodies and results are mapped from the parameter
; and return types.

; Makes attribute names such as WolverineGet and Authorize, and the Results helpers, available.
(import Wolverine.Http)
(import Microsoft.AspNetCore.Http)
(import Microsoft.AspNetCore.Mvc)
(import Microsoft.AspNetCore.Authorization)
(import Microsoft.Extensions.DependencyInjection)
(import Microsoft.AspNetCore.Http.Results :as Results)

(define (append-two a b) (if (empty? a) b (cons (first a) (append-two (rest a) b))))
(define (append-all lists) (if (empty? lists) () (append-two (first lists) (append-all (rest lists)))))

;---- checks of what was written, each shown at the part that is wrong

(define %endpoint-verbs '("get" "post" "put" "delete" "patch" "head" "options"))
(define %endpoint-options '(":prefix" ":attributes" ":assembly-load-context"))
(define %lifetimes '(":singleton" ":scoped" ":transient"))

(define %endpoint-shape
  "An endpoint is (verb route (parameter...) body...), as in (get \"/todos\" () string \"x\").")

(define (%endpoint-fail part message label hint)
  (%syntax-error part "Bad endpoint" (System.String:Concat "defendpoints: " message) label hint))

(define (%endpoint-one-of? x xs) (some (lambda (y) (equals x y)) xs))

(define (endpoint-verb-attribute verb)
  (case verb
    get 'WolverineGet
    post 'WolverinePost
    put 'WolverinePut
    delete 'WolverineDelete
    patch 'WolverinePatch
    head 'WolverineHead
    options 'WolverineOptions))

; "GET /a", as an endpoint is called in errors.
(define (%endpoint-title verb route)
  (System.String:Concat (.ToUpperInvariant (pr-str verb)) " " route))

(define (%check-endpoint clause)
  (unless (and (list? clause) (not (empty? clause)))
    (%endpoint-fail clause "expected (verb route (parameter...) body...)" "this is not an endpoint" %endpoint-shape))
  (let (verb (first clause))
    (cond
     (keyword? verb)
     (unless (%endpoint-one-of? (pr-str verb) %endpoint-options)
       (%unknown-word verb "Unknown option" (System.String:Concat "defendpoints: unknown option " (pr-str verb))
                      "defendpoints has no such option" %endpoint-options "options"))
     (not (%endpoint-one-of? (pr-str verb) %endpoint-verbs))
     (%unknown-word verb "Unknown verb" (System.String:Concat "defendpoints: unknown verb " (pr-str verb) ", expected get, post, put, delete, patch, head or options")
                    "this is not a verb" %endpoint-verbs "verbs")
     (empty? (rest clause))
     (%endpoint-fail clause "an endpoint needs a route, parameters and a body" "this has no route" %endpoint-shape)
     (not (string? (second clause)))
     (%endpoint-fail (second clause) "the route is a string" "a route is a string, such as \"/todos\"" %endpoint-shape)
     :else
     (%check-endpoint-rest clause (%endpoint-title verb (second clause))))))

(define (%check-endpoint-rest clause title)
  (let (given (rest (rest clause)))
    (cond
     (empty? given)
     (%endpoint-fail clause (System.String:Concat title " has no parameter list or body") "this has no parameter list"
                     %endpoint-shape)
     (not (list? (%binding-list (first given))))
     (%endpoint-fail (first given) (System.String:Concat title " needs its parameter list here")
                     "the parameter list goes here, [] for none" %endpoint-shape)
     :else
     (%check-endpoint-body clause (rest given) title))))

(define (%check-endpoint-body clause after title)
  (let (typed (and (not (empty? after)) (symbol? (first after)) (type-name? (first after)))
        body (if typed (rest after) after))
    ; A symbol that is no type, with more after it, can only be a type that was mistyped.
    (when (and (not typed) (not (empty? body)) (symbol? (first body)) (not (empty? (rest body))))
      (%endpoint-fail (first body) (System.String:Concat (pr-str (first body)) " is not a type")
                      "no type has this name"
                      "Write the type the endpoint returns, such as string, or leave it out for IResult."))
    (when (empty? body)
      (%endpoint-fail clause (System.String:Concat title " has no body") "this endpoint has no body"
                      "Add what it answers with after the parameters, as in (ok x)."))
    (%check-endpoint-await clause (if typed (first after) nil) body title)))

; Two endpoints of one verb and route would be one method twice. The second is shown, and the first marked.
(define (%check-routes clauses)
  (unless (empty? clauses)
    (let (first-one (first clauses)
          title (%endpoint-title (first first-one) (second first-one))
          again (filter (lambda (c) (equals (%endpoint-title (first c) (second c)) title)) (rest clauses)))
      (unless (empty? again)
        (%syntax-error (second (first again)) "Route written twice"
                       (System.String:Concat "defendpoints: " title " is written twice")
                       (System.String:Concat title " is declared again")
                       "Give it another route or verb, or keep one of the two."
                       (second first-one) "the first one"))
      (%check-routes (rest clauses)))))

; Only a method that returns a Task can wait. The expression that awaits is shown.
(define (%check-endpoint-await clause returns body title)
  (unless (and returns (.StartsWith (pr-str returns) "System.Threading.Tasks."))
    (let (waiting (filter (lambda (e) (awaits? e)) body))
      (unless (empty? waiting)
        (let (written (if returns (pr-str returns) "Microsoft.AspNetCore.Http.IResult"))
          (%syntax-error (first waiting) "Await needs a Task"
                         (System.String:Concat "defendpoints: " title " uses await, so it has to return a Task")
                         (System.String:Concat title " returns " written ", so it cannot await")
                         (System.String:Concat "Write the type it returns as System.Threading.Tasks.Task<" written ">.")))))))

; Nil is no result, which ASP.NET would only report as a null reference.
(define (%endpoint-result value endpoint route)
  (if (nil? value)
      (%syntax-error route "No result"
                     (System.String:Concat "defendpoints: " endpoint " gave nil where it needs an IResult")
                     (System.String:Concat endpoint " gave nil where it needs an IResult")
                     "End it with a result helper: (ok x) for what you found, or return (not-found) for a missing item")
      value))

; (verb route (parameter...) [ReturnType] [(:attributes ...)] body...) as a static method of the endpoint class.
(define (endpoint-member clause)
  (let (verb (first clause)
        route (second clause)
        parameters (second (rest clause))
        after (rest (rest (rest clause)))
        typed (and (not (empty? after)) (symbol? (first after)) (type-name? (first after)))
        returns (if typed (first after) 'Microsoft.AspNetCore.Http.IResult)
        body (if typed (rest after) after)
        written (and (not (empty? body)) (list? (first body)) (not (empty? (first body)))
                     (equals (first (first body)) :attributes))
        extra (if written (rest (first body)) ())
        body (if written (rest body) body)
        named (pr-str returns)
        body (if (or (.EndsWith named "IResult") (.EndsWith named "IResult>"))
                 (list `(%endpoint-result (do ,@body) ,(%endpoint-title verb route) (quote ,route)))
                 body))
    `(static ,(endpoint-name verb route) ,parameters ,returns
       (:attributes (,(endpoint-verb-attribute verb) ,route) ,@extra)
       ,@body)))

; (defendpoints Name option... (verb route (parameter...) [ReturnType] body...)...) defines a class of endpoints.
;   option: (:prefix "/api") puts that in front of every route
;           (:attributes ...) puts attributes on the class
;           (:assembly-load-context :default) keeps the class for as long as the process, which endpoints need and a
;           web evaluator does anyway
;   verb:   get, post, put, delete, patch, head or options
;   route:  "/todos/{id}", whose values are given to the parameters of the same name
;   parameter: (name Type [(:attributes (FromHeader :Name "X-Agent"))]); one that is not in the route is read from the
;           query string, or from the JSON body if it is of a class, or from a service if it has [FromServices]
;   body:   starts with (:attributes ...) to put attributes, such as (Authorize), on the method
(defmacro defendpoints (name & clauses)
  (unless (symbol? name)
    (%syntax-error name "Bad name" (System.String:Concat "defendpoints: expected a name, got " (pr-str name))
                   "this is not a name" "Name the endpoints, as in (defendpoints Todos (get \"/todos\" () string \"x\"))."))
  (doseq (clause clauses) (%check-endpoint clause))
  (let (is-option (lambda (clause) (equals (first clause) :prefix))
        is-attributes (lambda (clause) (equals (first clause) :attributes))
        prefixes (map (lambda (clause) `(RoutePrefix ,(second clause))) (filter is-option clauses))
        written (append-all (map rest (filter is-attributes clauses)))
        is-context (lambda (clause) (equals (first clause) :assembly-load-context))
        contexts (filter is-context clauses)
        endpoints (filter (lambda (clause) (not (or (is-option clause) (is-attributes clause) (is-context clause)))) clauses))
    (%check-routes endpoints)
    (when (not (empty? (filter (lambda (clause) (equals (second clause) :collectible)) contexts)))
      (raise-error "defendpoints: endpoints need the default assembly load context"))
    `(defclass ,name
       ,@contexts
       (:attributes ,@prefixes ,@written)
       ,@(map endpoint-member endpoints))))

; ---- services

; (service Type [lifetime] [instance-or-factory]) registers a service, in the order the forms are written.
;   (service Counter)                       one Counter, built by the container, shared by everything
;   (service Counter (new Counter 0))       that instance, shared by everything
;   (service Counter :scoped)               a lifetime, :singleton (the default), :scoped or :transient
;   (service Counter :scoped (lambda (provider) ...))   a function that is given the IServiceProvider and makes one
; An instance goes with the singleton lifetime only. configure-services is still there for anything else.
(defmacro service (type & options)
  (unless (symbol? type)
    (%syntax-error type "Bad service" (System.String:Concat "service: expected a type, got " (pr-str type))
                   "this is not a type" "Give the type to register, as in (service Counter)."))
  (let (named (and (not (empty? options)) (.StartsWith (pr-str (first options)) ":"))
        lifetime (if named (first options) :singleton)
        value (if named (rest options) options)
        method (case lifetime
                 :singleton "AddSingleton"
                 :scoped "AddScoped"
                 :transient "AddTransient"
                 (%unknown-word lifetime "Unknown lifetime"
                                (System.String:Concat "service: unknown lifetime " (pr-str lifetime) ", expected :singleton, :scoped or :transient")
                                "this is not a lifetime" %lifetimes "lifetimes"))
        add (new Lispish.Symbol (System.String:Concat "." method "<" (pr-str type) ">")))
    `(configure-services (lambda (services#) (,add services# ,@value)))))

; ---- results, for endpoints that return IResult

(define (ok & body) (if (empty? body) (Results:Ok) (Results:Ok (first body))))
(define (created url body) (Results:Created url body))
(define (no-content) (Results:NoContent))
(define (not-found & body) (if (empty? body) (Results:NotFound) (Results:NotFound (first body))))
(define (bad-request & body) (if (empty? body) (Results:BadRequest) (Results:BadRequest (first body))))
(define (status code) (Results:StatusCode code))
(define (text value) (Results:Text value))
