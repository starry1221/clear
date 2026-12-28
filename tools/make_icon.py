# -*- coding: utf-8 -*-
"""生成 DiskCleaner 应用图标 Assets/app.ico（多尺寸）。

设计：与界面 Logo 一致的蓝色圆角方块 + 白色垃圾桶（带桶盖、提手、两条竖槽）。
以 1024 超采样绘制，再缩放到各尺寸，保证小图标也足够清晰。
"""
from PIL import Image, ImageDraw
import os

OUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets")
os.makedirs(OUT_DIR, exist_ok=True)
ICO = os.path.join(OUT_DIR, "app.ico")
PREVIEW = os.path.join(os.path.dirname(os.path.abspath(__file__)), "icon-preview.png")

S = 1024  # 超采样画布


def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m


def vertical_gradient(size, top=(59, 130, 246), bottom=(29, 78, 216)):
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        t = y / (size - 1)
        r = round(top[0] + (bottom[0] - top[0]) * t)
        g = round(top[1] + (bottom[1] - top[1]) * t)
        b = round(top[2] + (bottom[2] - top[2]) * t)
        for x in range(size):
            px[x, y] = (r, g, b)
    return img


def render(master=S):
    """返回 RGBA 的 master 尺寸图标。"""
    # 背景：圆角方块 + 渐变，四角透明
    bg = vertical_gradient(master)
    img = Image.new("RGBA", (master, master), (0, 0, 0, 0))
    img.paste(bg, (0, 0), rounded_mask(master, int(master * 0.225)))
    d = ImageDraw.Draw(img)

    def F(v):
        return int(round(v * master))

    white = (255, 255, 255, 255)
    slot = (27, 79, 214, 255)  # 与渐变中段接近的蓝，作为竖槽颜色

    # 提手：上半圆角拱形（底部被桶盖盖住）
    d.rounded_rectangle([F(0.405), F(0.150), F(0.595), F(0.300)],
                        radius=F(0.070), outline=white, width=F(0.060))
    # 桶盖
    d.rounded_rectangle([F(0.215), F(0.280), F(0.785), F(0.348)],
                        radius=F(0.034), fill=white)
    # 桶身（上宽下窄的梯形）
    body = [(F(0.310), F(0.382)), (F(0.690), F(0.382)),
            (F(0.648), F(0.850)), (F(0.352), F(0.850))]
    d.polygon(body, fill=white)
    # 桶身底部圆角：补两个小圆并切平
    r = F(0.030)
    d.ellipse([F(0.352) - r, F(0.850) - 2 * r, F(0.352) + r, F(0.850)], fill=white)
    d.ellipse([F(0.648) - r, F(0.850) - 2 * r, F(0.648) + r, F(0.850)], fill=white)

    # 两条竖槽
    for cx in (0.437, 0.563):
        w = F(0.050)
        d.rounded_rectangle([F(cx) - w // 2, F(0.450), F(cx) + w // 2, F(0.770)],
                            radius=w // 2, fill=slot)

    return img


def main():
    master = render()
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [master.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(ICO, format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    # 预览图：256 放大 + 各小尺寸拼在一张浅色底图上，便于人工检查
    prev = Image.new("RGB", (760, 300), (244, 245, 247))
    big = master.resize((256, 256), Image.LANCZOS)
    prev.paste(big, (22, 22), big)
    x = 310
    y = 30
    for s in [128, 64, 48, 40, 32, 24, 20, 16]:
        im = master.resize((s, s), Image.LANCZOS)
        prev.paste(im, (x, y), im)
        x += s + 16
        if x > 600:
            x = 310
            y += 136
    prev.save(PREVIEW)
    print("wrote", ICO, "frames", sizes, "master", master.size)
    print("preview", PREVIEW)


if __name__ == "__main__":
    main()
