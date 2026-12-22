#!/usr/bin/env python3
"""Writes the outlines of printable ASCII from a TrueType font as the text that the constant Data of
src/Lispish/Terminal/VectorFontData.cs holds (each line indented, inside a raw string literal).
Usage: make-vector-font.py Roboto-Regular.ttf > glyphs.txt   (needs fontTools). One line a glyph: code, advance, then path
commands in font units (M x y, L x y, Q cx cy x y, Z), y up."""
import sys
from fontTools.ttLib import TTFont
from fontTools.pens.basePen import BasePen

class Pen(BasePen):
    def __init__(self, gs):
        super().__init__(gs); self.out = []
    def _moveTo(self, p): self.out.append("M %d %d" % (round(p[0]), round(p[1])))
    def _lineTo(self, p): self.out.append("L %d %d" % (round(p[0]), round(p[1])))
    def _qCurveToOne(self, c, p): self.out.append("Q %d %d %d %d" % (round(c[0]), round(c[1]), round(p[0]), round(p[1])))
    def _curveToOne(self, a, b, p): self.out.append("C %d %d %d %d %d %d" % (*map(round, (*a, *b, *p)),))
    def _closePath(self): self.out.append("Z")

font = TTFont(sys.argv[1])
cmap, gs, hmtx = font.getBestCmap(), font.getGlyphSet(), font["hmtx"]
print("# units-per-em %d, ascent %d, descent %d" % (font["head"].unitsPerEm, font["hhea"].ascent, font["hhea"].descent))
for code in range(33, 127):
    name = cmap[code]
    pen = Pen(gs); gs[name].draw(pen)
    print(code, hmtx[name][0], " ".join(pen.out))
print("32", hmtx[cmap[32]][0])
