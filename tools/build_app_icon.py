from pathlib import Path
import json
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
SCALE = 4
image = Image.new('RGBA', (256 * SCALE, 256 * SCALE), (0, 0, 0, 0))
draw = ImageDraw.Draw(image)
svg = ['<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">', '<title>Slicer Cleaner - print layers and cleaning brush</title>']


def polygon(points, fill, stroke=None, width=1):
    coords = [(round(x * SCALE), round(y * SCALE)) for x, y in points]
    draw.polygon(coords, fill=fill)
    if stroke:
        draw.line(coords + [coords[0]], fill=stroke, width=round(width * SCALE), joint='curve')
    shape = ' '.join(str(x) + ',' + str(y) for x, y in points)
    svg.append('<polygon points="' + shape + '" fill="' + fill + '"' + (' stroke="' + stroke + '" stroke-width="' + str(width) + '" stroke-linejoin="round"' if stroke else '') + '/>')


def line(points, color, width):
    coords = [(round(x * SCALE), round(y * SCALE)) for x, y in points]
    draw.line(coords, fill=color, width=round(width * SCALE), joint='curve')
    radius = width * SCALE / 2
    for x, y in (coords[0], coords[-1]):
        draw.ellipse((round(x-radius), round(y-radius), round(x+radius), round(y+radius)), fill=color)
    svg.append('<polyline points="' + ' '.join(str(x) + ',' + str(y) for x,y in points) + '" fill="none" stroke="' + color + '" stroke-width="' + str(width) + '" stroke-linecap="round" stroke-linejoin="round"/>')


draw.rounded_rectangle((10*SCALE,10*SCALE,246*SCALE,246*SCALE), radius=52*SCALE, fill='#147F91')
svg.append('<rect x="10" y="10" width="236" height="236" rx="52" fill="#147F91"/>')
polygon([(35,147),(105,110),(175,147),(105,184)], '#0B4A5B', '#9DD7DF', 6)
polygon([(35,116),(105,79),(175,116),(105,153)], '#106175', '#B5E6EB', 6)
polygon([(35,85),(105,48),(175,85),(105,122)], '#D8F3F4', '#FFFFFF', 5)
line([(211,48),(149,143)], '#0B4A5B', 23)
line([(211,48),(149,143)], '#FFFFFF', 15)
polygon([(130,138),(173,165),(153,214),(95,177)], '#FFD071', '#FFF1CC', 5)
polygon([(134,131),(179,159),(171,173),(126,145)], '#153E4D')
line([(120,159),(109,181)], '#C98B3B', 3)
line([(134,167),(123,190)], '#C98B3B', 3)
line([(148,176),(138,200)], '#C98B3B', 3)
polygon([(204,185),(208,195),(219,199),(208,203),(204,214),(200,203),(189,199),(200,195)], '#FFFFFF')
svg.append('</svg>')
(ROOT / 'assets').mkdir(exist_ok=True)
(ROOT / 'assets/SlicerCleaner.svg').write_text('\n'.join(svg)+'\n', encoding='utf-8')
bitmap = image.resize((256,256), Image.Resampling.LANCZOS)
bitmap.save(ROOT / 'assets/SlicerCleaner-icon.png')
bitmap.save(ROOT / 'source/SlicerCleaner.ico', format='ICO', sizes=[(n,n) for n in (16,20,24,32,40,48,64,128,256)], bitmap_format='bmp')
print(json.dumps({'icon':'source/SlicerCleaner.ico','vector':'assets/SlicerCleaner.svg','sizes':[16,20,24,32,40,48,64,128,256]}))
