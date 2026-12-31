; lispish.results: what a call may or may not give, as values to match.

(module lispish.results (export Option Result Some None Ok Failure Some? None? Ok? Failure? Option? Result?))

(defunion Option<T>
  (Some (value :type T))
  (None))

(defunion Result<T>
  (Ok (value :type T))
  (Failure (reason :type String)))
