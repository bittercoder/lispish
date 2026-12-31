(defn pick [&key mode role]
  (declare (limit role [:worker :task] :when mode :strict))
  role)
(pick :mode :strict :role :lead)
