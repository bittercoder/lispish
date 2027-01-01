;; title: Strict mode
;; description: Have every type accounted for before the program runs.
;; topic: Types
;; icon: types.svg

(language :types :strict) ; the default; :loose turns it off

(defenum Colour :red :green)

(defn name-of [(colour :type Colour)] :returns String
  (match colour :red "R" :green "G"))

(defn id [x] x) ; strict mode reports this one
(println (name-of :red))
(println (strict-check))
