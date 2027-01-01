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

(defn append-two [a b] :returns Any (if (empty? (%assume (or Seq nil) a)) b (cons (first (%assume (or Seq nil) a)) (%assume (or Seq nil) (append-two (rest (%assume (or Seq nil) a)) b)))))
(defn append-all [lists] :returns Any (if (empty? (%assume (or Seq nil) lists)) () (append-two (first (%assume (or Seq nil) lists)) (append-all (rest (%assume (or Seq nil) lists))))))

;---- checks of what was written, each shown at the part that is wrong

(def %lifetimes '(":singleton" ":scoped" ":transient"))

(defn endpoint-verb-attribute [verb] :returns Any
  (case verb
    get 'WolverineGet
    post 'WolverinePost
    put 'WolverinePut
    delete 'WolverineDelete
    patch 'WolverinePatch
    head 'WolverineHead
    options 'WolverineOptions))

; "GET /a", as an endpoint is called in errors.
(defn %endpoint-title [verb route]
  (System.String:Concat (.ToUpperInvariant (pr-str verb)) " " route))

(defn %check-endpoint [clause] :returns Any
  (%check-endpoint-words clause)
  (let [verb (first (%assume (or Seq nil) clause))]
    (cond
     (keyword? verb) nil
     (empty? (rest (%assume (or Seq nil) clause)))
     (%endpoint-fail clause "an endpoint needs a route, parameters and a body" "this has no route" %endpoint-shape)
     (not (string? (second (%assume (or Seq nil) clause))))
     (%endpoint-fail (second (%assume (or Seq nil) clause)) "the route is a string" "a route is a string, such as \"/todos\"" %endpoint-shape)
     :else
     (%check-endpoint-rest clause (%endpoint-title verb (second (%assume (or Seq nil) clause)))))))

(defn %check-endpoint-rest [clause title] :returns Any
  (let [given (rest (rest (%assume (or Seq nil) clause)))]
    (cond
     (empty? given)
     (%endpoint-fail clause (System.String:Concat title " has no parameter vector or body") "this has no parameter vector"
                     %endpoint-shape)
     (not (list? (%binding-list (first given) "defendpoints")))
     (%endpoint-fail (first given) (System.String:Concat title " needs its parameter vector here")
                     "the parameter vector goes here, [] for none" %endpoint-shape)
     :else
     (%check-endpoint-body clause (rest given) title))))

(defn %check-endpoint-body [clause after title] :returns Any
  (let [typed (and (not (empty? (%assume (or Seq nil) after))) (symbol? (first (%assume (or Seq nil) after))) (type-name? (first (%assume (or Seq nil) after))))
        body (if typed (rest (%assume (or Seq nil) after)) after)]
    ; A symbol that is no type, with more after it, can only be a type that was mistyped.
    (when (and (not typed) (not (empty? (%assume (or Seq nil) body))) (symbol? (first (%assume (or Seq nil) body))) (not (empty? (rest (%assume (or Seq nil) body)))))
      (%endpoint-fail (first (%assume (or Seq nil) body)) (System.String:Concat (pr-str (first (%assume (or Seq nil) body))) " is not a type")
                      "no type has this name"
                      "Write the type the endpoint returns, such as string, or leave it out for IResult."))
    (when (empty? (%assume (or Seq nil) body))
      (%endpoint-fail clause (System.String:Concat title " has no body") "this endpoint has no body"
                      "Add what it answers with after the parameters, as in (ok x)."))
    (%check-endpoint-await clause (if typed (first (%assume (or Seq nil) after)) nil) body title)))

; Two endpoints of one verb and route would be one method twice. The second is shown, and the first marked.
(defn %check-routes [clauses] :returns Any
  (unless (empty? (%assume (or Seq nil) clauses))
    (let [first-one (first (%assume (or Seq nil) clauses))
          title (%endpoint-title (first (%assume (or Seq nil) first-one)) (second (%assume (or Seq nil) first-one)))
          again (filter (fn [c] (equals (%endpoint-title (first (%assume (or Seq nil) c)) (second (%assume (or Seq nil) c))) title)) (rest (%assume (or Seq nil) clauses)))]
      (unless (empty? again)
        (%syntax-error (second (%assume (or Seq nil) (first again))) "Route written twice"
                       (System.String:Concat "defendpoints: " title " is written twice")
                       (System.String:Concat title " is declared again")
                       "Give it another route or verb, or keep one of the two."
                       (second (%assume (or Seq nil) first-one)) "the first one"))
      (%check-routes (rest (%assume (or Seq nil) clauses))))))

; Only a method that returns a Task can wait. The expression that awaits is shown.
(defn %check-endpoint-await [clause returns body title] :returns Any
  (unless (and (some? returns) (.StartsWith (pr-str returns) "System.Threading.Tasks."))
    (let [waiting (filter (fn [e] (awaits? e)) (%assume (or Seq nil) body))]
      (unless (empty? waiting)
        (let [written (if (some? returns) (pr-str returns) "Microsoft.AspNetCore.Http.IResult")]
          (%syntax-error (first waiting) "Await needs a Task"
                         (System.String:Concat "defendpoints: " title " uses await, so it has to return a Task")
                         (System.String:Concat title " returns " written ", so it cannot await")
                         (System.String:Concat "Write the type it returns as System.Threading.Tasks.Task<" written ">.")))))))

; Nil is no result, which ASP.NET would only report as a null reference.
(defn %endpoint-result [value endpoint route] :returns Any
  (if (nil? value)
      (%syntax-error route "No result"
                     (System.String:Concat "defendpoints: " endpoint " gave nil where it needs an IResult")
                     (System.String:Concat endpoint " gave nil where it needs an IResult")
                     "End it with a result helper: (ok x) for what you found, or return (not-found) for a missing item")
      value))

; (verb route [parameter...] [ReturnType] [(:meta ...)] body...) as a static method of the endpoint class.
(defn endpoint-member [clause] :returns Any
  (let [verb (first (%assume (or Seq nil) clause))
        route (second (%assume (or Seq nil) clause))
        parameters (second (rest (%assume (or Seq nil) clause)))
        after (rest (rest (rest (%assume (or Seq nil) clause))))
        typed (and (not (empty? after)) (symbol? (first after)) (type-name? (first after)))
        returns (if typed (first after) 'Microsoft.AspNetCore.Http.IResult)
        body (if typed (rest after) after)
        written (and (not (empty? body)) (list? (first body)) (not (empty? (%assume (or Seq nil) (first body))))
                     (equals (first (%assume (or Seq nil) (first body))) :meta))
        extra (if written (rest (%assume (or Seq nil) (first body))) ())
        body (if written (rest body) body)
        named (pr-str returns)
        body (if (or (.EndsWith named "IResult") (.EndsWith named "IResult>"))
                 (list `(%endpoint-result (do ~@body) ~(%endpoint-title verb route) (quote ~route)))
                 body)]
    `(static ~(endpoint-name verb route) ~parameters ~returns
       (:meta (~(endpoint-verb-attribute verb) ~route) ~@extra)
       ~@body)))

; (defendpoints Name option... (verb route [parameter...] [ReturnType] body...)...) defines a class of endpoints.
;   option: (:prefix "/api") puts that in front of every route
;           (:meta ...) puts attributes on the class
;           (:assembly-load-context :default) keeps the class for as long as the process, which endpoints need and a
;           web evaluator does anyway
;   verb:   get, post, put, delete, patch, head or options
;   route:  "/todos/{id}", whose values are given to the parameters of the same name
;   parameter: (name Type [(:meta (FromHeader :Name "X-Agent"))]); one that is not in the route is read from the
;           query string, or from the JSON body if it is of a class, or from a service if it has [FromServices]
;   body:   starts with (:meta ...) to put attributes, such as (Authorize), on the method
(defmacro defendpoints [name & clauses]
  (unless (symbol? name)
    (%syntax-error name "Bad name" (System.String:Concat "defendpoints: expected a name, got " (pr-str name))
                   "this is not a name" "Name the endpoints, as in (defendpoints Todos (get \"/todos\" [] string \"x\"))."))
  (doseq [clause clauses] (%check-endpoint clause))
  (let [is-option (fn [clause] (equals (first (%assume (or Seq nil) clause)) :prefix))
        is-attributes (fn [clause] (equals (first (%assume (or Seq nil) clause)) :meta))
        prefixes (map (fn [clause] `(RoutePrefix ~(second (%assume (or Seq nil) clause)))) (filter is-option clauses))
        written (append-all (map rest (filter is-attributes clauses)))
        is-context (fn [clause] (equals (first (%assume (or Seq nil) clause)) :assembly-load-context))
        contexts (filter is-context clauses)
        endpoints (filter (fn [clause] (not (%assume Boolean (or (is-option clause) (is-attributes clause) (is-context clause))))) clauses)]
    (%check-routes endpoints)
    (when (not (empty? (filter (fn [clause] (equals (second (%assume (or Seq nil) clause)) :collectible)) contexts)))
      (raise-error "defendpoints: endpoints need the default assembly load context"))
    `(defclass ~name
       ~@contexts
       ~(cons :meta (concat prefixes (%assume (or Seq nil) written)))
       ~@(map endpoint-member endpoints))))

; ---- services

; (service Type [lifetime] [instance-or-factory]) registers a service, in the order the forms are written.
;   (service Counter)                       one Counter, built by the container, shared by everything
;   (service Counter (new Counter 0))       that instance, shared by everything
;   (service Counter :scoped)               a lifetime, :singleton (the default), :scoped or :transient
;   (service Counter :scoped (fn [provider] ...))   a function that is given the IServiceProvider and makes one
; An instance goes with the singleton lifetime only. configure-services is still there for anything else.
(defmacro service [type & options]
  (unless (symbol? type)
    (%syntax-error type "Bad service" (System.String:Concat "service: expected a type, got " (pr-str type))
                   "this is not a type" "Give the type to register, as in (service Counter)."))
  (let [named (and (not (empty? options)) (.StartsWith (pr-str (first options)) ":"))
        lifetime (if named (first options) :singleton)
        value (if named (rest options) options)
        method (case lifetime
                 :singleton "AddSingleton"
                 :scoped "AddScoped"
                 :transient "AddTransient"
                 (%unknown-word lifetime "Unknown lifetime"
                                (System.String:Concat "service: unknown lifetime " (pr-str lifetime) ", expected :singleton, :scoped or :transient")
                                "this is not a lifetime" %lifetimes "lifetimes"))
        add (new Lispish.Symbol (System.String:Concat "." method "<" (pr-str type) ">"))]
    `(configure-services (fn [services#] (~add services# ~@value)))))

; ---- results, for endpoints that return IResult

(defn ok [& body] :returns Any (if (empty? body) (Results:Ok) (Results:Ok (first body))))
(defn created [url body] :returns Any (Results:Created url body))
(defn no-content [] :returns Any (Results:NoContent))
(defn not-found [& body] :returns Any (if (empty? body) (Results:NotFound) (Results:NotFound (first body))))
(defn bad-request [& body] :returns Any (if (empty? body) (Results:BadRequest) (Results:BadRequest (first body))))
(defn status [code] :returns Any (Results:StatusCode code))
(defn text [value] :returns Any (Results:Text value))
