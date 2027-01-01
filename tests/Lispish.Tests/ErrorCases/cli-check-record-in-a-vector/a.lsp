(module a (export Order ship))
(defrecord Order [name])
(defn ship [(os :type (Vector Order))] os)
