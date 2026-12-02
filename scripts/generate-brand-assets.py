"""
Procedural vector brand generator for PoE Drafter.
Modern 2-tone Windows 11 taskbar icon — "Tabula Rasa" 6-Link:
  - Warm off-white Tabula Rasa linen/parchment superellipse (#F5F0E6 -> #E3DBCC).
  - Crisp, airy deep charcoal-ink (#20242E) Path of Exile 6-Link with open cream
    socket interiors and top-right Keystone diamond — instant PoE recognition, effortless
    legibility at 16px/24px on both dark Windows 11 taskbars and light Explorer surfaces.

Produces:
  - src/PoESlotOptimizer.App/Assets/poe-drafter.svg   (editable master vector source)
  - src/PoESlotOptimizer.App/Assets/poe-drafter.png   (512x512 crisp supersampled PNG)
  - src/PoESlotOptimizer.App/Assets/poe-drafter.ico   (optical multi-res 16..256 Windows icon)
  - scripts/assets/wizard-sidebar.bmp                  (164x314 Inno Setup 100% DPI banner)
  - scripts/assets/wizard-sidebar-200.bmp              (328x628 Inno Setup 200% DPI banner)
  - scripts/assets/wizard-small.bmp                    (55x55 Inno Setup 100% DPI header)
  - scripts/assets/wizard-small-200.bmp                (110x110 Inno Setup 200% DPI header)
"""
import math
import os
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

REPO_ROOT = Path(__file__).resolve().parent.parent
APP_ASSETS = REPO_ROOT / "src" / "PoESlotOptimizer.App" / "Assets"
INSTALLER_ASSETS = REPO_ROOT / "scripts" / "assets"
APP_ASSETS.mkdir(parents=True, exist_ok=True)
INSTALLER_ASSETS.mkdir(parents=True, exist_ok=True)

# "Tabula Rasa" Warm Linen Off-White + Deep Charcoal Ink + Pure White Sockets
TABULA_TOP = (245, 240, 230)   # #F5F0E6 warm linen ivory
TABULA_BOT = (227, 219, 204)   # #E3DBCC subtle parchment depth
INK = (32, 36, 46, 255)        # #20242E crisp deep charcoal ink
PURE_WHITE = (255, 255, 255, 255)
OBS_BOT = (15, 17, 22, 255)
TABULA_ACCENT = (229, 221, 206, 255)
SLATE_SUB = (154, 164, 180, 255)


def squircle_points(cx, cy, r, power=4.4, steps=240):
    """Curvature-continuous superellipse (modern Windows 11 / macOS squircle)."""
    pts = []
    inv_p = 2.0 / power
    for i in range(steps):
        theta = (2.0 * math.pi * i) / steps
        ct, st = math.cos(theta), math.sin(theta)
        pts.append((cx + r * math.copysign(abs(ct) ** inv_p, ct), cy + r * math.copysign(abs(st) ** inv_p, st)))
    return pts


def draw_thick_segment(draw, p0, p1, half_w, fill=255):
    dx, dy = p1[0] - p0[0], p1[1] - p0[1]
    length = math.hypot(dx, dy) or 1.0
    nx, ny = -dy / length * half_w, dx / length * half_w
    draw.polygon(
        [
            (p0[0] + nx, p0[1] + ny),
            (p1[0] + nx, p1[1] + ny),
            (p1[0] - nx, p1[1] - ny),
            (p0[0] - nx, p0[1] - ny),
        ],
        fill=fill,
    )


def diamond_points(cx, cy, r):
    return [(cx, cy - r), (cx + r, cy), (cx, cy + r), (cx - r, cy)]


def render_emblem(size=1024, transparent_bg=True, small_optical=False):
    """
    Renders the Tabula Rasa off-white linen squircle with a crisp, airy charcoal-ink
    PoE 6-Link and pure-white socket centers.
    """
    S = size
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0) if transparent_bg else TABULA_BOT + (255,))

    # 1. Warm off-white Tabula Rasa linen squircle tile
    tile_r = S * (0.480 if small_optical else 0.470)
    tile_pts = squircle_points(S * 0.5, S * 0.5, tile_r, power=4.4)
    tile_mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(tile_mask).polygon(tile_pts, fill=255)

    grad = Image.new("RGBA", (S, S))
    gd = ImageDraw.Draw(grad)
    for y in range(S):
        t = y / max(1, S - 1)
        col = tuple(int(TABULA_TOP[i] + (TABULA_BOT[i] - TABULA_TOP[i]) * t) for i in range(3)) + (255,)
        gd.line([(0, y), (S, y)], fill=col)
    img.paste(grad, (0, 0), tile_mask)

    # Whisper-thin inner edge definition so the off-white tile separates cleanly on light Explorer too
    edge = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(edge).polygon(tile_pts, outline=(186, 176, 158, 120), width=max(2, int(S * 0.008)))
    edge_clipped = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    edge_clipped.paste(edge, (0, 0), tile_mask)
    img = Image.alpha_composite(img, edge_clipped)

    # 2. Pure 2-tone airy charcoal-ink 6-Link snake (open cream socket interiors matching Tabula linen)
    ink_mask = Image.new("L", (S, S), 0)
    di = ImageDraw.Draw(ink_mask)

    xs = [S * 0.340, S * 0.660]
    ys = [S * 0.242, S * 0.500, S * 0.758]

    if small_optical:
        bar_hw = S * 0.030
        rad = S * 0.091
        hole_ratio = 0.52
    else:
        bar_hw = S * 0.026
        rad = S * 0.088
        hole_ratio = 0.55

    nodes = [
        (xs[0], ys[0]),  # Top-Left
        (xs[1], ys[0]),  # Top-Right (Keystone / Frontier apex socket)
        (xs[1], ys[1]),  # Mid-Right
        (xs[0], ys[1]),  # Mid-Left
        (xs[0], ys[2]),  # Bottom-Left
        (xs[1], ys[2]),  # Bottom-Right
    ]

    for i in range(len(nodes) - 1):
        draw_thick_segment(di, nodes[i], nodes[i + 1], bar_hw, 255)

    for idx, (nx, ny) in enumerate(nodes):
        if idx == 1:
            dr = rad * 1.18
            dhr = dr * hole_ratio
            di.polygon(diamond_points(nx, ny, dr), fill=255)
            di.polygon(diamond_points(nx, ny, dhr), fill=0)
        else:
            hr = rad * hole_ratio
            di.ellipse([nx - rad, ny - rad, nx + rad, ny + rad], fill=255)
            di.ellipse([nx - hr, ny - hr, nx + hr, ny + hr], fill=0)

    img.paste(Image.new("RGBA", (S, S), INK), (0, 0), ink_mask)
    return img


def write_svg(path: Path):
    """Generates clean resolution-independent 512x512 master vector matching the Tabula Rasa 6-Link."""
    pts = squircle_points(256, 256, 240.6, power=4.4, steps=120)
    squircle_d = "M " + " L ".join(f"{x:.1f},{y:.1f}" for x, y in pts) + " Z"
    x0, x1 = 174.1, 337.9
    y0, y1, y2 = 123.9, 256.0, 388.1
    r = 45.1
    hr = 24.8
    dr = 53.2
    dhr = 29.2

    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">
  <defs>
    <linearGradient id="tabulaLinen" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0%" stop-color="#F5F0E6"/>
      <stop offset="100%" stop-color="#E3DBCC"/>
    </linearGradient>
    <mask id="sixLinkInkMask">
      <rect width="512" height="512" fill="black"/>
      <polyline points="{x0},{y0} {x1},{y0} {x1},{y1} {x0},{y1} {x0},{y2} {x1},{y2}"
                fill="none" stroke="white" stroke-width="26.6" stroke-linejoin="miter"/>
      <circle cx="{x0}" cy="{y0}" r="{r}" fill="white"/>
      <polygon points="{x1},{y0 - dr} {x1 + dr},{y0} {x1},{y0 + dr} {x1 - dr},{y0}" fill="white"/>
      <circle cx="{x1}" cy="{y1}" r="{r}" fill="white"/>
      <circle cx="{x0}" cy="{y1}" r="{r}" fill="white"/>
      <circle cx="{x0}" cy="{y2}" r="{r}" fill="white"/>
      <circle cx="{x1}" cy="{y2}" r="{r}" fill="white"/>
      <circle cx="{x0}" cy="{y0}" r="{hr}" fill="black"/>
      <polygon points="{x1},{y0 - dhr} {x1 + dhr},{y0} {x1},{y0 + dhr} {x1 - dhr},{y0}" fill="black"/>
      <circle cx="{x1}" cy="{y1}" r="{hr}" fill="black"/>
      <circle cx="{x0}" cy="{y1}" r="{hr}" fill="black"/>
      <circle cx="{x0}" cy="{y2}" r="{hr}" fill="black"/>
      <circle cx="{x1}" cy="{y2}" r="{hr}" fill="black"/>
    </mask>
  </defs>
  <path d="{squircle_d}" fill="url(#tabulaLinen)" stroke="#BAB09E" stroke-opacity="0.45" stroke-width="3"/>
  <!-- Pure 2-Tone Charcoal-Ink 6-Link Frame (open Tabula cream sockets) -->
  <rect width="512" height="512" fill="#20242E" mask="url(#sixLinkInkMask)"/>
</svg>
"""
    path.write_text(svg, encoding="utf-8")


def load_font(size, bold=False):
    candidates = [
        r"C:\Windows\Fonts\segoeuib.ttf" if bold else r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\calibrib.ttf" if bold else r"C:\Windows\Fonts\calibri.ttf",
        r"C:\Windows\Fonts\arialbd.ttf" if bold else r"C:\Windows\Fonts\arial.ttf",
    ]
    for p in candidates:
        if os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def render_wizard_sidebar(emblem_hi, width, height):
    """Renders a sleek matte charcoal & warm Tabula ivory vertical sidebar for Inno Setup."""
    W, H = width * 2, height * 2
    img = Image.new("RGBA", (W, H), OBS_BOT)
    draw = ImageDraw.Draw(img, "RGBA")

    for y in range(H):
        t = y / max(1, H - 1)
        r = int(24 + (15 - 24) * t)
        g = int(26 + (17 - 26) * t)
        b = int(33 + (22 - 33) * t)
        draw.line([(0, y), (W, y)], fill=(r, g, b, 255))

    # Subtle warm ivory ambient lift directly behind the Tabula icon
    cx = int(W * 0.5)
    cy = int(H * 0.33)
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gdraw = ImageDraw.Draw(glow)
    gr = int(W * 0.42)
    gdraw.ellipse([cx - gr, cy - gr, cx + gr, cy + gr], fill=(238, 230, 214, 30))
    glow = glow.filter(ImageFilter.GaussianBlur(radius=W * 0.16))
    img = Image.alpha_composite(img, glow)
    draw = ImageDraw.Draw(img, "RGBA")

    # Clean hairline right edge
    draw.line([(W - 2, 0), (W - 2, H)], fill=(255, 255, 255, 22), width=2)

    # Crisp centered Tabula Rasa 6-Link squircle icon
    emb_sz = int(W * 0.50)
    emb = emblem_hi.resize((emb_sz, emb_sz), Image.Resampling.LANCZOS)
    img.alpha_composite(emb, (cx - emb_sz // 2, cy - emb_sz // 2))

    # Clean modern typography
    title_font = load_font(int(W * 0.132), bold=True)
    sub_font = load_font(int(W * 0.066), bold=False)
    foot_font = load_font(int(W * 0.056), bold=False)

    draw.text((cx, int(H * 0.555)), "PoE Drafter", font=title_font, fill=(248, 245, 238, 255), anchor="mm")

    rule_y = int(H * 0.618)
    draw.line([(int(W * 0.34), rule_y), (int(W * 0.66), rule_y)], fill=TABULA_ACCENT, width=3)

    draw.text((cx, int(H * 0.668)), "Path of Exile", font=sub_font, fill=(226, 222, 214, 255), anchor="mm")
    draw.text((cx, int(H * 0.710)), "Build Drafter", font=sub_font, fill=(226, 222, 214, 255), anchor="mm")

    draw.text((cx, int(H * 0.875)), "Powered by", font=foot_font, fill=SLATE_SUB, anchor="mm")
    draw.text((cx, int(H * 0.912)), "Path of Building 3.30", font=foot_font, fill=(216, 222, 232, 255), anchor="mm")
    draw.text((cx, int(H * 0.946)), "& live poe.ninja", font=foot_font, fill=SLATE_SUB, anchor="mm")

    return img.resize((width, height), Image.Resampling.LANCZOS).convert("RGB")


def render_wizard_small(emblem_hi, size):
    """Renders crisp top-right Inno Setup page header icon on clean white surface."""
    S = size * 2
    img = Image.new("RGBA", (S, S), (255, 255, 255, 255))
    emb_sz = int(S * 0.88)
    emb = emblem_hi.resize((emb_sz, emb_sz), Image.Resampling.LANCZOS)
    pad = (S - emb_sz) // 2
    img.alpha_composite(emb, (pad, pad))
    return img.resize((size, size), Image.Resampling.LANCZOS).convert("RGB")


def main():
    print("Rendering Tabula Rasa 6-Link PoE Drafter assets...")
    write_svg(APP_ASSETS / "poe-drafter.svg")

    emblem_hi = render_emblem(1024, transparent_bg=True, small_optical=False)
    emblem_small_hi = render_emblem(512, transparent_bg=True, small_optical=True)

    emblem_512 = emblem_hi.resize((512, 512), Image.Resampling.LANCZOS)
    emblem_512.save(APP_ASSETS / "poe-drafter.png", format="PNG")

    frames = {
        256: emblem_hi.resize((256, 256), Image.Resampling.LANCZOS),
        128: emblem_hi.resize((128, 128), Image.Resampling.LANCZOS),
        64: emblem_hi.resize((64, 64), Image.Resampling.LANCZOS),
        48: emblem_hi.resize((48, 48), Image.Resampling.LANCZOS),
        32: emblem_hi.resize((32, 32), Image.Resampling.LANCZOS),
        24: emblem_small_hi.resize((24, 24), Image.Resampling.LANCZOS),
        16: emblem_small_hi.resize((16, 16), Image.Resampling.LANCZOS),
    }
    frames[256].save(
        APP_ASSETS / "poe-drafter.ico",
        format="ICO",
        append_images=[frames[128], frames[64], frames[48], frames[32], frames[24], frames[16]],
    )

    render_wizard_sidebar(emblem_hi, 164, 314).save(INSTALLER_ASSETS / "wizard-sidebar.bmp", format="BMP")
    render_wizard_sidebar(emblem_hi, 328, 628).save(INSTALLER_ASSETS / "wizard-sidebar-200.bmp", format="BMP")
    render_wizard_small(emblem_hi, 55).save(INSTALLER_ASSETS / "wizard-small.bmp", format="BMP")
    render_wizard_small(emblem_hi, 110).save(INSTALLER_ASSETS / "wizard-small-200.bmp", format="BMP")

    # Optional taskbar verification strip when --taskbar-preview <src_tb> <out_png> is passed
    if len(sys.argv) == 4 and sys.argv[1] == "--taskbar-preview":
        tb = Image.open(sys.argv[2]).convert("RGBA")
        tb_w, tb_h = tb.size
        bg_sample = tb.getpixel((tb_w - 2, tb_h // 2))
        strip = Image.new("RGBA", (tb_w + 48, tb_h), bg_sample)
        strip.paste(tb, (0, 0))
        strip.alpha_composite(frames[24], (tb_w + 10, (tb_h - 24) // 2))

        sheet = Image.new("RGBA", (1020, 340), (26, 27, 30, 255))
        draw = ImageDraw.Draw(sheet)
        font = load_font(15, bold=True)
        draw.text((24, 16), "Pure 2-Tone Tabula Rasa 6-Link (256 / 64 / 32 / 24 / 16 px) + Mounted on Your Taskbar", font=font, fill=(235, 235, 240, 255))
        sheet.alpha_composite(frames[256].resize((176, 176), Image.Resampling.LANCZOS), (24, 48))
        sheet.alpha_composite(frames[64], (228, 48))
        sheet.alpha_composite(frames[32], (314, 48))
        sheet.alpha_composite(frames[24], (368, 48))
        sheet.alpha_composite(frames[16], (414, 48))
        # Light background swatch to confirm Explorer legibility
        draw.rounded_rectangle([470, 48, 860, 224], radius=12, fill=(243, 243, 243, 255))
        sheet.alpha_composite(frames[128], (494, 72))
        sheet.alpha_composite(frames[48], (652, 72))
        sheet.alpha_composite(frames[24], (724, 72))
        sheet.alpha_composite(frames[16], (770, 72))
        sw, sh = int(strip.width * 1.40), int(strip.height * 1.40)
        sheet.alpha_composite(strip.resize((sw, sh), Image.Resampling.LANCZOS), (24, 252))
        sheet.convert("RGB").save(sys.argv[3], format="PNG")
        print(f"Taskbar preview written to {sys.argv[3]}")

    with Image.open(APP_ASSETS / "poe-drafter.ico") as check_ico:
        print(f"ICO embedded sizes: {sorted(check_ico.info.get('sizes', []))}")

    print("Brand assets generated cleanly:")
    for p in [
        APP_ASSETS / "poe-drafter.svg",
        APP_ASSETS / "poe-drafter.png",
        APP_ASSETS / "poe-drafter.ico",
        INSTALLER_ASSETS / "wizard-sidebar.bmp",
        INSTALLER_ASSETS / "wizard-sidebar-200.bmp",
        INSTALLER_ASSETS / "wizard-small.bmp",
        INSTALLER_ASSETS / "wizard-small-200.bmp",
    ]:
        print(f"  - {p.name} ({p.stat().st_size:,} bytes)")


if __name__ == "__main__":
    main()
