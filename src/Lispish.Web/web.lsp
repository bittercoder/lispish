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

(define (endpoint-verb-attribute verb)
  (case verb
    get 'WolverineGet
    post 'WolverinePost
    put 'WolverinePut
    delete 'WolverineDelete
    patch 'WolverinePatch
    head 'WolverineHead
    options 'WolverineOptions
    (throw (new System.ArgumentException
                (System.String:Concat "defendpoints: unknown verb " (pr-str verb) ", expected get, post, put, delete, patch, head or options")))))

; Nil is no result, which ASP.NET would only report as a null reference.
(define (%endpoint-result value endpoint)
  (if (nil? value)
      (raise-error (System.String:Concat "defendpoints: " endpoint " gave nil where it needs an IResult. End it with a result helper: (ok x) for what you found, or return (not-found) for a missing item"))
      value))

; (verb route (parameter...) [ReturnType] [(:attributes ...)] body...) as a static method of the endpoint class.
(define (endpoint-member clause)
  (let (verb (first clause)
        route (second clause)
        parameters (second (rest clause))
        after (rest (rest (rest clause)))
        typed (and (not (empty? after)) (symbol? (first after)) (type-name? (first after)))
        ; A symbol that is no type, with more after it, can only be a type that was mistyped.
        checked (if (and (not typed) (not (empty? after)) (symbol? (first after)) (not (empty? (rest after))))
                    (throw (new System.ArgumentException
                                (System.String:Concat "defendpoints: " (pr-str (first after)) " is not a type, and a symbol alone does nothing before the rest of a body")))
                    nil)
        returns (if typed (first after) 'Microsoft.AspNetCore.Http.IResult)
        body (if typed (rest after) after)
        written (and (not (empty? body)) (list? (first body)) (not (empty? (first body)))
                     (equals (first (first body)) :attributes))
        extra (if written (rest (first body)) ())
        body (if written (rest body) body)
        named (pr-str returns)
        body (if (or (.EndsWith named "IResult") (.EndsWith named "IResult>"))
                 (list `(%endpoint-result (do ,@body)
                                          ,(System.String:Concat (.ToUpperInvariant (pr-str verb)) " " route)))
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
  (let (is-option (lambda (clause) (equals (first clause) :prefix))
        is-attributes (lambda (clause) (equals (first clause) :attributes))
        prefixes (map (lambda (clause) `(RoutePrefix ,(second clause))) (filter is-option clauses))
        written (append-all (map rest (filter is-attributes clauses)))
        is-context (lambda (clause) (equals (first clause) :assembly-load-context))
        contexts (filter is-context clauses)
        endpoints (filter (lambda (clause) (not (or (is-option clause) (is-attributes clause) (is-context clause)))) clauses))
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
  (let (named (and (not (empty? options)) (.StartsWith (pr-str (first options)) ":"))
        lifetime (if named (first options) :singleton)
        value (if named (rest options) options)
        method (case lifetime
                 :singleton "AddSingleton"
                 :scoped "AddScoped"
                 :transient "AddTransient"
                 (throw (new System.ArgumentException
                             (System.String:Concat "service: unknown lifetime " (pr-str lifetime) ", expected :singleton, :scoped or :transient"))))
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
