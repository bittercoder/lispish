(module b (export mk)) (defrecord Order [(y :type Integer)]) (defn mk [] :returns Order (Order 2))
