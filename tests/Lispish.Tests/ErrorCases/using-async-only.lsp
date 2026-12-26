(defclass Feed (:implements System.IAsyncDisposable (DisposeAsync [this] (System.Threading.Tasks.ValueTask))))
(using [feed (new Feed)] 1)
