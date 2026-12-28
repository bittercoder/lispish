(def tags (tref #{}))
(dosync (reset! tags (mutable-set :a)))
