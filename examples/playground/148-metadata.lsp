;; title: Metadata
;; description: Say things about definitions, and read them back.
;; topic: The language
;; icon: types.svg

(defmeta route "Where it is served."
  [(path :type String)] :on #{:function})

(defn orders (:meta (route "/orders") (since "1.0")) [] "all")
(defn users (:meta (route "/users")) [] "everyone")

(println (names :meta route))
(println (meta-of orders route))
(println (meta orders))
