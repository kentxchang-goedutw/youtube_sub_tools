"""產生軟體圖示：馬卡龍＋播放鍵＋字幕條。用法：python make_icon.py"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

S = 4  # 超取樣倍率
N = 256 * S
HERE = Path(__file__).resolve().parent


def box(*v):
    return [x * S for x in v]


def gradient(mask, top, bottom, y0, y1):
    layer = Image.new("RGBA", (N, N))
    d = ImageDraw.Draw(layer)
    for y in range(N):
        t = min(max((y / S - y0) / (y1 - y0), 0), 1)
        d.line([(0, y), (N, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)) + (255,))
    layer.putalpha(mask)
    return layer


def mask(draw_fn):
    m = Image.new("L", (N, N), 0)
    draw_fn(ImageDraw.Draw(m))
    return m


def feet(d, y, r=9):
    for i in range(13):
        x = 38 + i * 15
        d.ellipse(box(x - r, y - r, x + r, y + r), fill=255)


img = Image.new("RGBA", (N, N))
# 薄荷綠圓角底
img.alpha_composite(gradient(mask(lambda d: d.rounded_rectangle(box(6, 6, 250, 250), 58 * S, fill=255)), (214, 246, 234), (160, 224, 205), 6, 250))
# 陰影
shadow = Image.new("RGBA", (N, N))
ImageDraw.Draw(shadow).ellipse(box(42, 204, 214, 236), fill=(70, 130, 115, 120))
img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(8 * S)))
# 下殼、內餡、上殼
img.alpha_composite(gradient(mask(lambda d: (d.rounded_rectangle(box(28, 160, 228, 222), 30 * S, fill=255), feet(d, 166))), (250, 158, 190), (236, 124, 165), 160, 222))
img.alpha_composite(gradient(mask(lambda d: d.rounded_rectangle(box(34, 136, 222, 164), 13 * S, fill=255)), (255, 250, 226), (255, 229, 160), 136, 164))
img.alpha_composite(gradient(mask(lambda d: (d.rounded_rectangle(box(28, 34, 228, 136), 66 * S, fill=255), d.rectangle(box(28, 100, 228, 132), fill=255), feet(d, 134))), (255, 190, 212), (246, 140, 178), 34, 140))
# 高光
shine = Image.new("RGBA", (N, N))
ImageDraw.Draw(shine).arc(box(42, 46, 130, 134), 190, 262, fill=(255, 255, 255, 190), width=8 * S)
img.alpha_composite(shine)
# 播放鍵
d = ImageDraw.Draw(img)
d.ellipse(box(90, 48, 166, 124), fill=(255, 255, 255, 255))
tri = [(118 * S, 67 * S), (118 * S, 105 * S), (149 * S, 86 * S)]
d.polygon(tri, fill=(233, 92, 143, 255))
d.line(tri + [tri[0], tri[1]], fill=(233, 92, 143, 255), width=7 * S, joint="curve")
# 字幕條
d.rounded_rectangle(box(58, 184, 128, 196), 6 * S, fill=(255, 255, 255, 255))
d.rounded_rectangle(box(138, 184, 198, 196), 6 * S, fill=(255, 255, 255, 255))
d.rounded_rectangle(box(82, 202, 174, 212), 5 * S, fill=(255, 255, 255, 225))

png = img.resize((256, 256), Image.LANCZOS)
png.save(HERE / "app_icon.png")
png.save(HERE / "app_icon.ico", sizes=[(s, s) for s in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
