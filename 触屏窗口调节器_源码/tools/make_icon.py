# -*- coding: utf-8 -*-
"""生成「触屏窗口调节器」图标（多尺寸 .ico）。

设计：圆角应用底板 + 窗口轮廓 + 四边触屏调节按钮（与程序实际 UI 一致）。
用法：python make_icon.py [输出目录]
"""
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFilter

SS = 4  # 超采样倍数
CANVAS = 256


def lerp(a, b, t):
    return a + (b - a) * t


def mix(c1, c2, t):
    return tuple(int(round(lerp(c1[i], c2[i], t))) for i in range(3))


def gradient_image(w, h, tl, br, tr=None, bl=None):
    """对角/四角渐变。tl/br 主色，tr/bl 默认由 tl/br 混合。"""
    tr = tr or tl
    bl = bl or br
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        fy = y / max(1, h - 1)
        for x in range(w):
            fx = x / max(1, w - 1)
            top = mix(tl, tr, fx)
            bot = mix(bl, br, fx)
            px[x, y] = mix(top, bot, fy)
    return img


def rounded_mask(w, h, box, radius):
    m = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(m)
    s = w / CANVAS
    d.rounded_rectangle([box[0] * s, box[1] * s, box[2] * s, box[3] * s], radius=radius * s, fill=255)
    return m


def draw_tile(draw, s, palette):
    top, bottom = palette["tile_top"], palette["tile_bottom"]
    # 渐变在外部用 gradient_image 完成；这里只负责高光与描边
    # 顶部柔和高光
    hi = Image.new("RGBA", draw.im.size, (0, 0, 0, 0))
    hd = ImageDraw.Draw(hi)
    if palette["style"] == "blue":
        hd.ellipse([-70 * s, -150 * s, 210 * s, 95 * s], fill=(255, 255, 255, 46))
        hi = hi.filter(ImageFilter.GaussianBlur(24 * s))
        draw._image.alpha_composite(hi)
        # 内描边
        d2 = ImageDraw.Draw(draw._image)
        d2.rounded_rectangle([10 * s, 10 * s, 246 * s, 246 * s], radius=56 * s,
                             outline=(255, 255, 255, 48), width=max(1, int(2.2 * s)))
    else:
        hd.ellipse([-70 * s, -160 * s, 230 * s, 100 * s], fill=(255, 255, 255, 190))
        hi = hi.filter(ImageFilter.GaussianBlur(24 * s))
        draw._image.alpha_composite(hi)
        d2 = ImageDraw.Draw(draw._image)
        d2.rounded_rectangle([10 * s, 10 * s, 246 * s, 246 * s], radius=56 * s,
                             outline=(255, 255, 255, 160), width=max(1, int(2.0 * s)))
        d2.rounded_rectangle([9 * s, 9 * s, 247 * s, 247 * s], radius=57 * s,
                             outline=palette["tile_border"], width=max(1, int(2.2 * s)))


def arrow_icon(draw, cx, cy, horizontal, s, color, width=5.0, length=20.0, head=7.0):
    """在 (cx, cy) 画双向箭头（坐标基于 256 网格）。"""
    if horizontal:
        x0, x1 = cx - length / 2, cx + length / 2
        y = cy
        draw.line([x0 * s, y * s, x1 * s, y * s], fill=color, width=max(2, int(width * s)))
        for sign in (-1, 1):
            tip_x = cx + sign * length / 2
            base_x = tip_x - sign * head
            draw.line([base_x * s, (y - head * 0.8) * s, tip_x * s, y * s], fill=color, width=max(2, int(width * s)))
            draw.line([base_x * s, (y + head * 0.8) * s, tip_x * s, y * s], fill=color, width=max(2, int(width * s)))
    else:
        y0, y1 = cy - length / 2, cy + length / 2
        x = cx
        draw.line([x * s, y0 * s, x * s, y1 * s], fill=color, width=max(2, int(width * s)))
        for sign in (-1, 1):
            tip_y = cy + sign * length / 2
            base_y = tip_y - sign * head
            draw.line([(x - head * 0.8) * s, base_y * s, x * s, tip_y * s], fill=color, width=max(2, int(width * s)))
            draw.line([(x + head * 0.8) * s, base_y * s, x * s, tip_y * s], fill=color, width=max(2, int(width * s)))


def draw_icon(size, variant="A"):
    """以 size 为目标像素尺寸，返回 RGBA 图像（超采样绘制后缩放）。"""
    s = (size * SS) / CANVAS
    W = size * SS
    blue = variant == "A" or variant == "C"
    palette = {
        "style": "blue" if blue else "light",
        "tile_top": (44, 148, 255) if blue else (255, 255, 255),
        "tile_bottom": (8, 78, 208) if blue else (226, 237, 250),
        "tile_border": (196, 210, 230),
    }

    # 1) 阴影层
    shadow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    sd.rounded_rectangle([10 * s, 14 * s, 246 * s, 250 * s], radius=56 * s, fill=(10, 30, 70, 90))
    shadow = shadow.filter(ImageFilter.GaussianBlur(10 * s))

    # 2) 底板
    tile = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    if blue:
        grad = gradient_image(W, W, palette["tile_top"], palette["tile_bottom"],
                              tr=(30, 128, 250), bl=(10, 92, 222))
    else:
        grad = gradient_image(W, W, palette["tile_top"], palette["tile_bottom"],
                              tr=(250, 252, 255), bl=(236, 243, 252))
    mask = rounded_mask(W, W, (8, 8, 248, 248), 56)
    tile.paste(grad, (0, 0), mask)

    # 3) 底板高光/描边
    hi = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    hd = ImageDraw.Draw(hi)
    if blue:
        hd.ellipse([-80 * s, -170 * s, 230 * s, 100 * s], fill=(255, 255, 255, 60))
    else:
        hd.ellipse([-80 * s, -180 * s, 240 * s, 105 * s], fill=(255, 255, 255, 210))
    hi = hi.filter(ImageFilter.GaussianBlur(26 * s))
    hi.putalpha(Image.composite(hi.getchannel("A"), Image.new("L", (W, W), 0), mask))
    tile = Image.alpha_composite(tile, hi)
    td = ImageDraw.Draw(tile)
    if blue:
        td.rounded_rectangle([9.5 * s, 9.5 * s, 246.5 * s, 246.5 * s], radius=56.5 * s,
                             outline=(255, 255, 255, 46), width=max(1, int(2.2 * s)))
    else:
        td.rounded_rectangle([9.2 * s, 9.2 * s, 246.8 * s, 246.8 * s], radius=56.8 * s,
                             outline=(188, 204, 228, 255), width=max(1, int(2.4 * s)))

    img = Image.alpha_composite(shadow, tile)
    d = ImageDraw.Draw(img)

    # 4) 窗口
    if variant == "A":  # 蓝底 + 白色线框窗 + 白色圆按钮(蓝箭头)
        win_box = (68, 78, 188, 180)
        # 窗体外发光/阴影
        win_shadow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        wsd = ImageDraw.Draw(win_shadow)
        wsd.rounded_rectangle([win_box[0] * s, (win_box[1] + 5) * s, win_box[2] * s, (win_box[3] + 7) * s],
                              radius=18 * s, fill=(4, 34, 96, 110))
        win_shadow = win_shadow.filter(ImageFilter.GaussianBlur(6 * s))
        img = Image.alpha_composite(img, win_shadow)
        d = ImageDraw.Draw(img)
        # 白色窗框（先实心，再挖出内窗）
        d.rounded_rectangle([win_box[0] * s, win_box[1] * s, win_box[2] * s, win_box[3] * s],
                            radius=18 * s, fill=(255, 255, 255, 255))
        inner = (79, 96, 177, 169)
        # 用底板同款蓝色渐变填充内窗
        grad_inner = gradient_image(int((inner[2] - inner[0]) * s), int((inner[3] - inner[1]) * s),
                                    (36, 134, 250), (8, 82, 210), tr=(28, 120, 246), bl=(8, 86, 214))
        inner_mask = Image.new("L", grad_inner.size, 0)
        ImageDraw.Draw(inner_mask).rounded_rectangle([0, 0, grad_inner.size[0] - 1, grad_inner.size[1] - 1],
                                                     radius=int(9 * s), fill=255)
        img.paste(grad_inner, (int(inner[0] * s), int(inner[1] * s)), inner_mask)
        d = ImageDraw.Draw(img)
        # 标题栏三个小点
        for i in range(3):
            cx, cy = 87 + i * 10, 87.5
            r = 3.0
            d.ellipse([(cx - r) * s, (cy - r) * s, (cx + r) * s, (cy + r) * s], fill=(255, 255, 255, 235))
        # 四边按钮
        handles = [(64, 129, True), (192, 129, True), (128, 74, False), (128, 184, False)]
        # 按钮阴影
        hs = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        hsd = ImageDraw.Draw(hs)
        for cx, cy, _ in handles:
            hsd.ellipse([(cx - 24) * s, (cy - 22) * s, (cx + 24) * s, (cy + 26) * s], fill=(2, 28, 82, 120))
        hs = hs.filter(ImageFilter.GaussianBlur(6 * s))
        img = Image.alpha_composite(img, hs)
        d = ImageDraw.Draw(img)
        for cx, cy, horiz in handles:
            r = 21.5
            d.ellipse([(cx - r) * s, (cy - r) * s, (cx + r) * s, (cy + r) * s], fill=(255, 255, 255, 255))
            arrow_icon(d, cx, cy, horiz, s, (12, 92, 218, 255), width=5.2, length=20, head=6.5)

    elif variant == "B":  # 浅色底 + 蓝色窗口 + 蓝色圆按钮(白箭头)
        win_box = (68, 78, 188, 180)
        wsh = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        wsd = ImageDraw.Draw(wsh)
        wsd.rounded_rectangle([win_box[0] * s, (win_box[1] + 5) * s, win_box[2] * s, (win_box[3] + 7) * s],
                              radius=18 * s, fill=(30, 70, 140, 70))
        wsh = wsh.filter(ImageFilter.GaussianBlur(5 * s))
        img = Image.alpha_composite(img, wsh)
        d = ImageDraw.Draw(img)
        # 蓝色窗框 + 浅色内窗
        d.rounded_rectangle([win_box[0] * s, win_box[1] * s, win_box[2] * s, win_box[3] * s],
                            radius=18 * s, fill=(255, 255, 255, 255))
        grad_win = gradient_image(int((win_box[2] - win_box[0]) * s), int((win_box[3] - win_box[1]) * s),
                                  (40, 146, 255), (8, 76, 205), tr=(30, 126, 248), bl=(10, 88, 218))
        win_mask = Image.new("L", grad_win.size, 0)
        ImageDraw.Draw(win_mask).rounded_rectangle([0, 0, grad_win.size[0] - 1, grad_win.size[1] - 1],
                                                   radius=int(18 * s), fill=255)
        img.paste(grad_win, (int(win_box[0] * s), int(win_box[1] * s)), win_mask)
        inner = (79, 97, 177, 170)
        grad_inner = gradient_image(int((inner[2] - inner[0]) * s), int((inner[3] - inner[1]) * s),
                                    (252, 254, 255), (235, 243, 253))
        inner_mask = Image.new("L", grad_inner.size, 0)
        ImageDraw.Draw(inner_mask).rounded_rectangle([0, 0, grad_inner.size[0] - 1, grad_inner.size[1] - 1],
                                                     radius=int(9 * s), fill=255)
        img.paste(grad_inner, (int(inner[0] * s), int(inner[1] * s)), inner_mask)
        d = ImageDraw.Draw(img)
        # 标题栏三个白点
        for i in range(3):
            cx, cy = 87 + i * 10, 87.5
            r = 3.0
            d.ellipse([(cx - r) * s, (cy - r) * s, (cx + r) * s, (cy + r) * s], fill=(255, 255, 255, 240))
        handles = [(64, 129, True), (192, 129, True), (128, 74, False), (128, 184, False)]
        # 按钮阴影
        hs = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        hsd = ImageDraw.Draw(hs)
        for cx, cy, _ in handles:
            hsd.ellipse([(cx - 24) * s, (cy - 22) * s, (cx + 24) * s, (cy + 26) * s], fill=(20, 60, 120, 95))
        hs = hs.filter(ImageFilter.GaussianBlur(5 * s))
        img = Image.alpha_composite(img, hs)
        d = ImageDraw.Draw(img)
        for cx, cy, horiz in handles:
            r = 21.5
            # 蓝色渐变按钮 + 白描边
            circ = Image.new("RGBA", (int(2 * r * s), int(2 * r * s)), (0, 0, 0, 0))
            cg = gradient_image(circ.size[0], circ.size[1], (64, 162, 255), (8, 78, 210))
            cm = Image.new("L", circ.size, 0)
            ImageDraw.Draw(cm).ellipse([0, 0, circ.size[0] - 1, circ.size[1] - 1], fill=255)
            circ.paste(cg, (0, 0), cm)
            cd = ImageDraw.Draw(circ)
            cd.ellipse([0, 0, circ.size[0] - 1, circ.size[1] - 1], outline=(255, 255, 255, 255),
                       width=int(3.4 * s))
            img.alpha_composite(circ, (int((cx - r) * s), int((cy - r) * s)))
            d = ImageDraw.Draw(img)
            arrow_icon(d, cx, cy, horiz, s, (255, 255, 255, 255), width=4.8, length=19, head=6.2)

    else:  # C: 蓝底 + 白色实心窗 + 蓝色按钮(白箭头+白描边)
        win_box = (70, 78, 186, 178)
        wsh = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        wsd = ImageDraw.Draw(wsh)
        wsd.rounded_rectangle([win_box[0] * s, (win_box[1] + 5) * s, win_box[2] * s, (win_box[3] + 7) * s],
                              radius=16 * s, fill=(4, 34, 96, 110))
        wsh = wsh.filter(ImageFilter.GaussianBlur(6 * s))
        img = Image.alpha_composite(img, wsh)
        d = ImageDraw.Draw(img)
        d.rounded_rectangle([win_box[0] * s, win_box[1] * s, win_box[2] * s, win_box[3] * s],
                            radius=16 * s, fill=(255, 255, 255, 255))
        # 窗口内蓝色标题栏/内容区（与底板同色系，形成白色窗框）
        inner = (79, 94, 177, 168)
        grad_inner = gradient_image(int((inner[2] - inner[0]) * s), int((inner[3] - inner[1]) * s),
                                    (44, 148, 255), (8, 78, 208))
        inner_mask = Image.new("L", grad_inner.size, 0)
        ImageDraw.Draw(inner_mask).rounded_rectangle([0, 0, grad_inner.size[0] - 1, grad_inner.size[1] - 1],
                                                     radius=int(8 * s), fill=255)
        img.paste(grad_inner, (int(inner[0] * s), int(inner[1] * s)), inner_mask)
        d = ImageDraw.Draw(img)
        for i in range(3):
            cx, cy = 87 + i * 10, 86.5
            r = 3.0
            d.ellipse([(cx - r) * s, (cy - r) * s, (cx + r) * s, (cy + r) * s], fill=(255, 255, 255, 235))
        handles = [(64, 128, True), (192, 128, True), (128, 74, False), (128, 184, False)]
        hs = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        hsd = ImageDraw.Draw(hs)
        for cx, cy, _ in handles:
            hsd.ellipse([(cx - 24) * s, (cy - 22) * s, (cx + 24) * s, (cy + 26) * s], fill=(2, 28, 82, 120))
        hs = hs.filter(ImageFilter.GaussianBlur(6 * s))
        img = Image.alpha_composite(img, hs)
        d = ImageDraw.Draw(img)
        for cx, cy, horiz in handles:
            r = 21.5
            circ = Image.new("RGBA", (int(2 * r * s), int(2 * r * s)), (0, 0, 0, 0))
            cg = gradient_image(circ.size[0], circ.size[1], (64, 162, 255), (8, 78, 210))
            cm = Image.new("L", circ.size, 0)
            ImageDraw.Draw(cm).ellipse([0, 0, circ.size[0] - 1, circ.size[1] - 1], fill=255)
            circ.paste(cg, (0, 0), cm)
            cd = ImageDraw.Draw(circ)
            cd.ellipse([0, 0, circ.size[0] - 1, circ.size[1] - 1], outline=(255, 255, 255, 255),
                       width=int(3.2 * s))
            img.alpha_composite(circ, (int((cx - r) * s), int((cy - r) * s)))
            d = ImageDraw.Draw(img)
            arrow_icon(d, cx, cy, horiz, s, (255, 255, 255, 255), width=4.8, length=19, head=6.2)

    # 5) 缩回目标尺寸
    return img.resize((size, size), Image.LANCZOS)


def contact_sheet(out_dir):
    variants = ["A", "B", "C"]
    sizes = [128, 64, 48, 32, 24, 16]
    pad = 16
    col_w = 128
    rows = []
    for bg_name, bg_col in (("light", (243, 243, 243, 255)), ("dark", (32, 32, 32, 255))):
        for v in variants:
            row = Image.new("RGBA", (pad + len(sizes) * (col_w + pad), 160), bg_col)
            x = pad
            for sz in sizes:
                icon = draw_icon(sz, v)
                row.alpha_composite(icon, (x + (col_w - sz) // 2, (160 - sz) // 2))
                x += col_w + pad
            rows.append(row)
    sheet = Image.new("RGBA", (rows[0].width, sum(r.height for r in rows)), (243, 243, 243, 255))
    y = 0
    for r in rows:
        sheet.alpha_composite(r, (0, y))
        y += r.height
    p = os.path.join(out_dir, "icon_candidates.png")
    sheet.save(p)
    print("contact sheet:", p)


def main():
    out_dir = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    os.makedirs(out_dir, exist_ok=True)
    variant = os.environ.get("ICON_VARIANT", "B")
    sizes = [16, 24, 32, 48, 64, 128, 256]
    # 主图（256 PNG）
    master = draw_icon(256, variant)
    master.save(os.path.join(out_dir, "app_icon.png"))
    # 多尺寸 ICO：每个尺寸单独绘制后写入
    ico_path = os.path.join(out_dir, "app.ico")
    frames = [draw_icon(sz, variant) for sz in (256, 128, 64, 48, 32, 24, 16)]
    frames[0].save(ico_path, format="ICO", sizes=[(s, s) for s in sizes],
                   append_images=frames[1:])
    print("icon:", ico_path, "variant", variant)


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--sheet":
        contact_sheet(sys.argv[2] if len(sys.argv) > 2 else ".")
    else:
        main()
