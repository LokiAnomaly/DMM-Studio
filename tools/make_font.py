"""Draws src/DmmStudio/Fonts/dmm-segments.ttf, an original seven-segment font. Needs fontTools."""
from pathlib import Path
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen

L, R, H = 50, 450, 700          # digit box
T, G, C = 96, 8, 56             # stroke, half gap, corner rounding
M = H / 2

# Each segment is a list of points; ("q", control, end) is a rounded corner.
A = [(L + C / 4 + G, H - C / 4), ("q", (L + C / 2 + G, H), (L + C + G, H)), (R - C - G, H),
     ("q", (R - C / 2 - G, H), (R - C / 4 - G, H - C / 4)), (R - T - G, H - T), (L + T + G, H - T)]
F = [(L + C / 4, H - C / 4 - G), (L + T, H - T - G), (L + T, M + T / 2 + G), (L + T / 2, M + G),
     (L, M + T / 2 + G), (L, H - C - G), ("q", (L, H - C / 2 - G), (L + C / 4, H - C / 4 - G))]
MID = [(L + T / 2 + G, M), (L + T + G, M + T / 2), (R - T - G, M + T / 2), (R - T / 2 - G, M),
       (R - T - G, M - T / 2), (L + T + G, M - T / 2)]


def flip(shape, x=False, y=False):
    def p(pt):
        return (L + R - pt[0] if x else pt[0], H - pt[1] if y else pt[1])
    return [("q", p(s[1]), p(s[2])) if s[0] == "q" else p(s) for s in shape]


SEG = {"a": A, "b": flip(F, x=True), "c": flip(F, x=True, y=True), "d": flip(A, y=True),
       "e": flip(F, y=True), "f": F, "g": MID}
DIGITS = ["abcdef", "bc", "abdeg", "abcdg", "bcfg", "acdfg", "acdefg", "abc", "abcdefg", "abcdfg"]


def glyph(shapes):
    pen = TTGlyphPen(None)
    for shape in shapes:
        pen.moveTo(tuple(map(round, shape[0])))
        for s in shape[1:]:
            if s[0] == "q":
                pen.qCurveTo(tuple(map(round, s[1])), tuple(map(round, s[2])))
            else:
                pen.lineTo(tuple(map(round, s)))
        pen.closePath()
    return pen.glyph()


glyphs = {".notdef": ([], 500), "space": ([], 500), "period": ([[(30, 0), (30, T), (30 + T, T), (30 + T, 0)]], 156),
          "hyphen": ([MID], 500), "L": ([SEG[s] for s in "def"], 500)}
for n, segments in enumerate(DIGITS):
    glyphs[f"d{n}"] = ([SEG[s] for s in segments], 500)
cmap = {32: "space", 45: "hyphen", 46: "period", 64: "L", 76: "L", **{48 + n: f"d{n}" for n in range(10)}}

fb = FontBuilder(1000, isTTF=True)
fb.setupGlyphOrder(list(glyphs))
fb.setupCharacterMap(cmap)
built = {name: glyph(shapes) for name, (shapes, _) in glyphs.items()}
fb.setupGlyf(built)
table = fb.font["glyf"]
for g in built.values():
    g.recalcBounds(table)
fb.setupHorizontalMetrics({name: (width, getattr(built[name], "xMin", 0)) for name, (_, width) in glyphs.items()})
fb.setupHorizontalHeader(ascent=850, descent=-150)
fb.setupNameTable({"familyName": "DMM Segments", "styleName": "Regular",
                   "copyright": "(c) 2026 LokiAnomaly. GPL v3."})
fb.setupOS2(sTypoAscender=850, sTypoDescender=-150, usWinAscent=850, usWinDescent=150)
fb.setupPost()
fb.save(Path(__file__).resolve().parent.parent / "src" / "DmmStudio" / "Fonts" / "dmm-segments.ttf")
