# Learn Lispish

This is a hands-on path through Lispish for programmers who haven't used a Lisp. You get it running, then learn the
basics by building a small till for a tea shop. Follow the pages in order.

`(cups :type Integer)` says that `cups` is a whole number.

```lisp
(defn order-cost [(cups :type Integer)] (* cups 3))

(order-cost 2)
;=> 6
```

Afterwards, [the language in depth](language.md) is your map of everything else.

## Set up

1. [Getting started](getting-started.md): run code on this site, in a terminal or from a file.
2. [Installing Lispish](installing.md): the tools and container images.
3. [Your first REPL session](tutorial-repl.md): type, make a mistake and fix it.

## Learn by example

4. [Values and names](tutorial-values.md): work with numbers and text, and record an order.
5. [Functions and decisions](tutorial-functions.md): price an order.
6. [Working with lists](tutorial-lists.md): handle many orders and add them up.
7. [Writing a program](tutorial-program.md): a project with a test.
