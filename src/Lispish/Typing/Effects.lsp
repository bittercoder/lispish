; What the built-in names do besides giving a result, which nothing else can tell. A name that is not here is unknown,
; unless it is written in Lispish, where it is worked out from what it calls. A pure one may be run by an editor while
; code is typed, so it must neither call a function that it is given, which is "given", nor make something without end, or of any
; size that is asked for, as padding does. "repeats" are the
; effects that a transaction does again each time it is run again.

(pure
  ; numbers
  + - * / = /= != not= equals < <= > >= inc dec zero? pos? neg? abs quot rem mod even? odd? min max
  number? integer? string? symbol? keyword? not xor nil? some? identity
  byte int bigint float double decimal
  ; text
  str pr-str join title-case symbol
  ; collections
  list list? vector vector? vec set set? hash-map hash-map? get assoc dissoc keys vals has? conj disj
  cons first rest last second nth count empty? car cdr caar cadr cdar cddr caaar caadr cadar caddr cdaar cdadr cddar cdddr
  cadddr cddddr append concat reverse distinct flatten take drop ordered? immutable? pair pair? pair-first pair-second
  ; what the language's own macros are written with
  %count-of %walkable %matches cached-seq System.String:Concat NoMatchingClause
  ; values
  type-of instance? satisfies? atom? tref? agent? chan? pid? ref?
  ; special forms
  if do cond and or quote quasiquote unquote unquote-splicing let fn lambda recur throw raise-error declare)

; These are pure but for the function that they are given, which is their first argument. A function of the program's
; that calls one of its own parameters is worked out in the same way.
(given
  map mapcat filter remove reduce some every? any? take-while %for-each)

(reads
  deref)

(effects
  swap! reset! compare-and-set! commute! set-validator! send send-off tell reply spawn spawn-link spawn-monitor
  put! >! >!! <! <!! offer! poll! close! exit link unlink monitor demonitor register unregister group-join group-leave
  group-send gensym load)

(repeats
  print println printf display display! update-display show-frame show-html show-image show-json show-mermaid show-svg
  add! remove! set-pair-first! set-pair-second! add-watch remove-watch)
