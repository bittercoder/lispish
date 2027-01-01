(module a (export Order ship))
(defrecord Order [name])
(defn ship [(o :type Order)] o)
