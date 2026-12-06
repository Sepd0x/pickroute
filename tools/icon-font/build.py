# Part of `node tools/icon-font/icons.mjs`: writes Pickroute Icons (TrueType) from the outlines Outline.cs made.
# Metrics as Segoe Fluent Icons: 2048 units, the em from the baseline up, every glyph 2048 wide. Same input, same file.
import json, sys
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.areaPen import AreaPen
from fontTools.pens.reverseContourPen import ReverseContourPen
from fontTools.ttLib.tables._g_l_y_f import Glyph

src, out = sys.argv[1], sys.argv[2]
icons = json.load(open(src, encoding='utf-8'))
UPM = 2048

def draw(pen, contours):
    for c in contours:
        x, y = c[0]
        pen.moveTo((round(x, 2), round(y, 2)))
        for s in c[1:]:
            if len(s) == 2:
                pen.lineTo((round(s[0], 2), round(s[1], 2)))
            else:
                pen.curveTo(*[(round(s[i], 2), round(s[i + 1], 2)) for i in (0, 2, 4)])
        pen.closePath()

order, glyphs, cmap, hmtx = ['.notdef'], {'.notdef': Glyph()}, {}, {'.notdef': (UPM, 0)}
for ic in icons:
    cp = int(ic['cp'], 16)
    name = 'uni%04X' % cp
    if name in glyphs:
        raise SystemExit(f'{ic["id"]}: U+{ic["cp"]} twice')
    area = AreaPen()
    draw(area, ic['contours'])
    tt = TTGlyphPen(None)
    pen = Cu2QuPen(tt, max_err=0.5, reverse_direction=False)
    # TrueType: the outside goes clockwise (a negative area here)
    draw(ReverseContourPen(pen) if area.value > 0 else pen, ic['contours'])
    g = tt.glyph()
    g.recalcBounds(None)
    order.append(name)
    glyphs[name] = g
    cmap[cp] = name
    hmtx[name] = (UPM, getattr(g, 'xMin', 0))

fb = FontBuilder(UPM, isTTF=True)
fb.setupGlyphOrder(order)
fb.setupCharacterMap(cmap)
fb.setupGlyf(glyphs)
fb.setupHorizontalMetrics(hmtx)
fb.setupHorizontalHeader(ascent=UPM, descent=0)
fb.setupNameTable({'familyName': 'Pickroute Icons', 'styleName': 'Regular', 'uniqueFontIdentifier': 'Pickroute Icons Regular',
                   'fullName': 'Pickroute Icons', 'psName': 'PickrouteIcons-Regular', 'version': 'Version 1.000'})
fb.setupOS2(sTypoAscender=UPM, sTypoDescender=0, sTypoLineGap=0, usWinAscent=UPM, usWinDescent=0, achVendID='PKRT',
            fsType=0, usWeightClass=400)
fb.setupPost()
fb.font['head'].created = fb.font['head'].modified = 3881174400  # 2023-01-01, so the same icons make the same file
fb.font['head'].flags |= 1 << 3
fb.font.recalcTimestamp = False
fb.save(out)
print(f'{len(icons)} glyphs')
