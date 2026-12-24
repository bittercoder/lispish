(define done (go (first 5)))
(await (go (<! done)))
(println "after")
(await (delay-async 100))
