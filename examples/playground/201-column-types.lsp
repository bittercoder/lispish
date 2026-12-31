;; title: Column types
;; description: Say which columns a frame has, and check data against it.
;; topic: Data
;; icon: frames.svg

(require lispish.frames :as f)
(defrecord Sale [(fruit :type String) (units :type (or Int64 nil))])
(def sales (expect (Frame Sale)
             (f/columns :fruit ["apple" "pear"] :units [30 nil])))

(defn total [(df :type (Frame (open {:units Int64})))]
  (f/agg df :units (sum :units)))

(println (total (f/drop-missing sales)))
(explain (Frame Sale) (f/drop sales :units))
