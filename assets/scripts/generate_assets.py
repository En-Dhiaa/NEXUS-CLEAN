"""Generate futuristic branding assets for NEXUS CLEAN."""
from __future__ import annotations

import math
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
ICONS_DIR = ROOT / "assets" / "icons"
INSTALLER_ASSETS_DIR = ROOT / "installer" / "assets"

BG_DARK = (11, 17, 27, 255)        # #0B111B
BG_SEC = (17, 28, 43, 255)         # #111C2B
CYAN = (54, 207, 255, 255)         # #36CFFF
VIOLET = (118, 107, 255, 255)      # #766BFF
SUCCESS = (54, 214, 154, 255)      # #36D69A
TEXT_LIGHT = (241, 245, 250, 255)  # #F1F5FA


def hex_points(cx: float, cy: float, radius: float, rotation_deg: float = -90.0) -> list[tuple[float, float]]:
    pts = []
    for i in range(6):
        angle = math.radians(rotation_deg + i * 60)
        pts.append((cx + radius * math.cos(angle), cy + radius * math.sin(angle)))
    return pts


def shield_points(cx: float, cy: float, w: float, h: float) -> list[tuple[float, float]]:
    return [
        (cx, cy - h * 0.50),
        (cx + w * 0.44, cy - h * 0.34),
        (cx + w * 0.40, cy + h * 0.08),
        (cx + w * 0.22, cy + h * 0.34),
        (cx, cy + h * 0.50),
        (cx - w * 0.22, cy + h * 0.34),
        (cx - w * 0.40, cy + h * 0.08),
        (cx - w * 0.44, cy - h * 0.34),
    ]


def lerp_color(c1: tuple[int, ...], c2: tuple[int, ...], t: float) -> tuple[int, int, int, int]:
    return tuple(int(c1[i] + (c2[i] - c1[i]) * t) for i in range(4))  # type: ignore[return-value]


def make_gradient_bg(size: int) -> Image.Image:
    img = Image.new("RGBA", (size, size), BG_DARK)
    draw = ImageDraw.Draw(img)
    cx = size / 2
    cy = size / 2
    for r in range(int(size * 0.6), 0, -4):
        t = 1.0 - r / (size * 0.6)
        alpha = int(55 * (t ** 1.8))
        color = (30, 80, 130, alpha)
        draw.ellipse((cx - r, cy - r, cx + r, cy + r), fill=color)
    return img


def draw_nexus_logo(size: int = 512) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    cx = cy = size / 2.0

    # Rounded dark badge base
    pad = int(size * 0.04)
    base = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    bd = ImageDraw.Draw(base)
    radius = int(size * 0.22)
    bd.rounded_rectangle((pad, pad, size - pad, size - pad), radius=radius, fill=BG_DARK)

    # Subtle outer gradient border
    border = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    brd = ImageDraw.Draw(border)
    for step in range(4):
        t = step / 3.0
        col = lerp_color(CYAN, VIOLET, t)
        col = (col[0], col[1], col[2], 180 - step * 35)
        brd.rounded_rectangle(
            (pad + step, pad + step, size - pad - step, size - pad - step),
            radius=max(1, radius - step),
            outline=col,
            width=max(2, size // 128),
        )

    # Soft cyan/violet glow layer
    glow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.polygon(hex_points(cx, cy, size * 0.36), outline=(54, 207, 255, 160), width=max(6, size // 32))
    gd.ellipse((cx - size * 0.16, cy - size * 0.16, cx + size * 0.16, cy + size * 0.16), fill=(118, 107, 255, 120))
    glow = glow.filter(ImageFilter.GaussianBlur(radius=size * 0.045))

    img = Image.alpha_composite(img, base)
    img = Image.alpha_composite(img, glow)
    img = Image.alpha_composite(img, border)

    # Draw outer hexagon shield
    d = ImageDraw.Draw(img)
    outer_hex = hex_points(cx, cy, size * 0.355)
    d.polygon(outer_hex, fill=(14, 24, 39, 235), outline=CYAN, width=max(3, size // 42))

    # Inner shield accent
    inner_shield = shield_points(cx, cy + size * 0.01, size * 0.50, size * 0.52)
    d.polygon(inner_shield, fill=(17, 28, 43, 255), outline=VIOLET, width=max(2, size // 64))

    # Diagonal stylized "N" neural bolt inside shield
    stroke = max(4, int(size * 0.055))
    x0 = cx - size * 0.135
    x1 = cx + size * 0.135
    y0 = cy - size * 0.135
    y1 = cy + size * 0.135

    d.line([(x0, y1), (x0, y0)], fill=CYAN, width=stroke)
    d.line([(x0, y0), (x1, y1)], fill=lerp_color(CYAN, VIOLET, 0.5), width=stroke)
    d.line([(x1, y1), (x1, y0)], fill=VIOLET, width=stroke)

    # Neural node circles
    nr = size * 0.036
    for (nx, ny, col) in [
        (x0, y0, CYAN),
        (x1, y1, VIOLET),
        (x0, y1, SUCCESS),
        (x1, y0, CYAN),
    ]:
        d.ellipse((nx - nr, ny - nr, nx + nr, ny + nr), fill=col, outline=TEXT_LIGHT, width=max(1, size // 180))

    # Spark highlight top right
    sx, sy = cx + size * 0.24, cy - size * 0.24
    sr = size * 0.052
    d.line([(sx - sr, sy), (sx + sr, sy)], fill=TEXT_LIGHT, width=max(2, size // 96))
    d.line([(sx, sy - sr), (sx, sy + sr)], fill=TEXT_LIGHT, width=max(2, size // 96))

    return img


def write_svg() -> None:
    svg = '''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
  <defs>
    <linearGradient id="accentGrad" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" stop-color="#36CFFF"/>
      <stop offset="100%" stop-color="#766BFF"/>
    </linearGradient>
    <radialGradient id="coreGlow" cx="50%" cy="50%" r="48%">
      <stop offset="0%" stop-color="#36CFFF" stop-opacity="0.32"/>
      <stop offset="60%" stop-color="#766BFF" stop-opacity="0.14"/>
      <stop offset="100%" stop-color="#0B111B" stop-opacity="0"/>
    </radialGradient>
  </defs>
  <rect x="10" y="10" width="236" height="236" rx="52" fill="#0B111B" stroke="url(#accentGrad)" stroke-width="5"/>
  <circle cx="128" cy="128" r="96" fill="url(#coreGlow)"/>
  <polygon points="128,36 207,82 207,174 128,220 49,174 49,82" fill="#0E1827" stroke="#36CFFF" stroke-width="6" stroke-linejoin="round"/>
  <path d="M128 60 L184 82 L179 138 L156 172 L128 194 L100 172 L77 138 L72 82 Z" fill="#111C2B" stroke="#766BFF" stroke-width="4" stroke-linejoin="round"/>
  <polyline points="94,162 94,94 162,162 162,94" fill="none" stroke="url(#accentGrad)" stroke-width="14" stroke-linecap="round" stroke-linejoin="round"/>
  <circle cx="94" cy="94" r="9" fill="#36CFFF" stroke="#F1F5FA" stroke-width="2"/>
  <circle cx="162" cy="162" r="9" fill="#766BFF" stroke="#F1F5FA" stroke-width="2"/>
  <circle cx="94" cy="162" r="9" fill="#36D69A" stroke="#F1F5FA" stroke-width="2"/>
  <circle cx="162" cy="94" r="9" fill="#36CFFF" stroke="#F1F5FA" stroke-width="2"/>
  <path d="M190 52 L190 74 M179 63 L201 63" stroke="#F1F5FA" stroke-width="4" stroke-linecap="round"/>
</svg>
'''
    (ICONS_DIR / "nexus-clean.svg").write_text(svg, encoding="utf-8")


def generate_wizard_sidebar(logo: Image.Image) -> None:
    w, h = 164, 314
    img = Image.new("RGB", (w, h), (11, 17, 27))
    draw = ImageDraw.Draw(img)

    # Vertical gradient
    for y in range(h):
        t = y / (h - 1)
        r = int(11 + 10 * t)
        g = int(17 + 14 * t)
        b = int(27 + 26 * t)
        draw.line([(0, y), (w, y)], fill=(r, g, b))

    # Futuristic grid lines
    for y in range(0, h, 24):
        draw.line([(0, y), (w, y)], fill=(22, 38, 60), width=1)
    for x in range(0, w, 24):
        draw.line([(x, 0), (x, h)], fill=(18, 32, 52), width=1)

    # Accent vertical bar on right edge
    for y in range(h):
        t = y / (h - 1)
        c = lerp_color(CYAN, VIOLET, t)
        draw.point((w - 1, y), fill=c[:3])
        draw.point((w - 2, y), fill=c[:3])

    # Place logo centered in upper half
    small_logo = logo.resize((104, 104), Image.Resampling.LANCZOS)
    img.paste(small_logo.convert("RGB"), ((w - 104) // 2, 52), small_logo)

    # Decorative cyan/violet scan lines beneath logo
    draw.rectangle((28, 178, w - 28, 180), fill=CYAN[:3])
    draw.rectangle((46, 186, w - 46, 188), fill=VIOLET[:3])

    # Minimal geometric bar indicators representing system care modules
    bar_colors = [CYAN[:3], SUCCESS[:3], VIOLET[:3], CYAN[:3]]
    bar_widths = [96, 76, 88, 64]
    for i, (bw, bc) in enumerate(zip(bar_widths, bar_colors)):
        y = 224 + i * 16
        draw.rectangle((28, y, 28 + 108, y + 6), fill=(24, 38, 58))
        draw.rectangle((28, y, 28 + bw, y + 6), fill=bc)

    img.save(INSTALLER_ASSETS_DIR / "wizard-sidebar.bmp", format="BMP")


def generate_wizard_header(logo: Image.Image) -> None:
    w, h = 55, 58
    img = Image.new("RGB", (w, h), (11, 17, 27))
    small = logo.resize((46, 46), Image.Resampling.LANCZOS)
    img.paste(small.convert("RGB"), (4, 6), small)
    img.save(INSTALLER_ASSETS_DIR / "wizard-header.bmp", format="BMP")


def main() -> None:
    ICONS_DIR.mkdir(parents=True, exist_ok=True)
    INSTALLER_ASSETS_DIR.mkdir(parents=True, exist_ok=True)

    logo_512 = draw_nexus_logo(512)
    logo_256 = logo_512.resize((256, 256), Image.Resampling.LANCZOS)
    logo_256.save(ICONS_DIR / "nexus-clean-256.png", format="PNG")

    ico_sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    logo_512.save(ICONS_DIR / "nexus-clean.ico", format="ICO", sizes=ico_sizes)

    write_svg()
    generate_wizard_sidebar(logo_512)
    generate_wizard_header(logo_512)
    print("Generated all branding and installer assets successfully.")


if __name__ == "__main__":
    main()
