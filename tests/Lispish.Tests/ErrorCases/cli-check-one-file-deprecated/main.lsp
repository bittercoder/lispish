(define (surface x) (* x x))
(define (area x) (surface x))
(deprecate area :since "1.4" :use surface)
(area 3)
