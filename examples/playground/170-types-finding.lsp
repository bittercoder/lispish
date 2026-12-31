;; title: Finding by type
;; description: Find a function by what it takes or gives, and read what is known of it.
;; topic: Types
;; icon: types.svg

(defrecord Order "Something bought." [(total :type Integer)])
(defn total-of [(o :type Order)] (:total o))
(defn largest [] :returns Order (Order 100))

(println (names :function :accepting Order))
(println (names :function :returning Order))
(println (types :with :total))
(doc Order)
