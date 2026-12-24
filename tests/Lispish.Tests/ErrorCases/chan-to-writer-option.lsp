(define out (.Writer (System.Threading.Channels.Channel:CreateUnbounded<object>)))
(to-writer (chan) out :stay)
