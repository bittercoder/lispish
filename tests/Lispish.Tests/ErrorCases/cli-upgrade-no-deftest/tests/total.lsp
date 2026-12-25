(require "../main.lsp")
(unless (= 3 (total 1 2)) (throw (new System.Exception "total is wrong")))
