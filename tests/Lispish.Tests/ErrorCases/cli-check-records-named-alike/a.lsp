(module a (export mk)) (defrecord Order [(x :type Integer)]) (defn mk [] :returns Order (Order 1))
