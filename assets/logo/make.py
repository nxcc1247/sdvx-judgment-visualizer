"""Build the logo files in this folder: the SVG sources, the PNG sizes, the banner PNG and the Windows icon.

The artwork is drawn in code below; text is converted to outlines so the SVGs do not depend on installed fonts.
Requirements: Python 3, fontTools, Pillow and Playwright for Python (pip install fonttools pillow playwright),
Microsoft Edge (Playwright drives the installed Edge, no browser download is needed),
and the fonts Segoe UI Variable (ships with Windows 11) and Noto Sans SC (NotoSansSC-VF.ttf).
Run: python assets/logo/make.py
"""
import io
import math
import os
import pathlib
import struct
import sys
import tempfile

from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from PIL import Image
from playwright.sync_api import Error as PlaywrightError
from playwright.sync_api import sync_playwright

HERE = pathlib.Path(__file__).resolve().parent
ICON = HERE / "VoltexStudio.ico"
PNG_DIR = HERE / "png"
ICON_SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
PNG_SIZES = (16, 24, 32, 48, 64, 128, 256, 512, 1024)
BANNER = ("banner.svg", 1280, 360)
TIMEOUT_MS = 15000
# CPU rasterisation and a fixed colour profile keep the output identical between runs and machines.
RENDER_ARGS = ["--disable-gpu", "--force-color-profile=srgb"]
TITLE = "VOLTEX STUDIO"  # large line of the banner
SUBTITLE = "判定工作台"  # small line under the judgment streak

LIME, LIME_HOT = "#C4F45A", "#F2FFD2"
CYAN, MAG, VIOLET = "#50D7FF", "#FF4FB8", "#8A6CFF"
SHEAR = 0.36  # dx per dy, same slant as the UI's cut buttons

_fonts = {}


def glyphs(path, loc):
    key = (path, tuple(sorted(loc.items())))
    if key not in _fonts:
        f = TTFont(font_file(path))
        _fonts[key] = (f.getGlyphSet(location=loc), f.getBestCmap(), f["head"].unitsPerEm)
    return _fonts[key]


def font_file(name):
    """Look in the system font folder, then in the per-user one."""
    for folder in (pathlib.Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts",
                   pathlib.Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft/Windows/Fonts"):
        if (folder / name).is_file():
            return str(folder / name)
    sys.exit(f"Font {name} was not found in the Windows font folders.")


SEGOE = ("SegUIVar.ttf", {"wght": 600, "opsz": 36})  # Segoe UI Variable Display Semibold
NOTO = ("NotoSansSC-VF.ttf", {"wght": 700})  # Noto Sans SC Bold


def num(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return "0" if s == "-0" else s


def text_d(font, s, size, x, y, tracking=0.0, anchor="start"):
    """Outline a string; returns (path data, width). Kerning is not applied (wide tracking makes it moot)."""
    gs, cmap, upm = glyphs(*font)
    k = size / upm
    width = sum(gs[cmap[ord(c)]].width * k for c in s) + tracking * (len(s) - 1)
    cx = x - (width if anchor == "end" else width / 2 if anchor == "middle" else 0)
    parts = []
    for c in s:
        g = gs[cmap[ord(c)]]
        pen = SVGPathPen(gs, ntos=num)
        g.draw(TransformPen(pen, (k, 0, 0, -k, cx, y)))
        parts.append(pen.getCommands())
        cx += g.width * k + tracking
    return " ".join(p for p in parts if p), width


def pts(p):
    return " ".join(f"{num(x)},{num(y)}" for x, y in p)


def octagon(L, T, R, B, big, small):
    """Plate outline: large cuts top-left and bottom-right, small cuts on the other two corners."""
    return [(L + big, T), (R - small, T), (R, T + small), (R, B - big), (R - big, B), (L + small, B), (L, B - small), (L, T + big)]


def inset_octagon(L, T, R, B, big, small, i):
    t = math.tan(math.radians(22.5))  # 45-degree cuts move by i*tan(22.5) along each edge
    return octagon(L + i, T + i, R - i, B - i, big - 2 * i * t, small - 2 * i * t)


def chip(x, y_bottom, w, h):
    return [(x, y_bottom), (x + w, y_bottom), (x + w + SHEAR * h, y_bottom - h), (x + SHEAR * h, y_bottom - h)]


def mirror(p, c):
    return [(2 * c - x, 2 * c - y) for x, y in p]


CHROME_STOPS = '''
    <stop offset="0" stop-color="#FFFFFF"/><stop offset="0.16" stop-color="#C7D0D8"/>
    <stop offset="0.34" stop-color="#56616C"/><stop offset="0.5" stop-color="#F3F7FA"/>
    <stop offset="0.64" stop-color="#8C97A2"/><stop offset="0.82" stop-color="#363E47"/>
    <stop offset="1" stop-color="#D9E1E8"/>'''


def hex_pattern(pid, a, stroke):
    h = math.sqrt(3) * a
    return (f'<pattern id="{pid}" patternUnits="userSpaceOnUse" width="{num(3 * a)}" height="{num(h)}">'
            f'<path d="M0,{num(h / 2)} L{num(a / 2)},0 L{num(1.5 * a)},0 L{num(2 * a)},{num(h / 2)} L{num(1.5 * a)},{num(h)} '
            f'L{num(a / 2)},{num(h)} Z M{num(2 * a)},{num(h / 2)} L{num(3 * a)},{num(h / 2)}" fill="none" stroke="{LIME}" stroke-width="{stroke}"/></pattern>')


def plate_group(labels=True, prefix=""):
    """The plate mark drawn in a 256 unit box; ids get a prefix so the group can be embedded twice."""
    q = prefix
    L, T, R, B, big, small = 22, 30, 234, 226, 46, 14
    plate = octagon(L, T, R, B, big, small)
    inner = inset_octagon(L, T, R, B, big, small, 11)
    cy, t = 128, 10
    early = chip(70, cy - t / 2 - 10, 56, 24)
    late = mirror(early, 128)
    defs = f'''
  <linearGradient id="{q}chrome" x1="0" y1="0" x2="1" y2="1">{CHROME_STOPS}
  </linearGradient>
  <linearGradient id="{q}panel" x1="0" y1="0" x2="0.4" y2="1">
    <stop offset="0" stop-color="#132131"/><stop offset="0.55" stop-color="#080C12"/><stop offset="1" stop-color="#1E0E2C"/>
  </linearGradient>
  <linearGradient id="{q}gloss" x1="0" y1="0" x2="0.55" y2="0.7">
    <stop offset="0" stop-color="#FFFFFF" stop-opacity="0.10"/><stop offset="0.5" stop-color="#FFFFFF" stop-opacity="0.02"/><stop offset="0.5" stop-color="#FFFFFF" stop-opacity="0"/>
  </linearGradient>
  <linearGradient id="{q}early" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#FF8AD8"/><stop offset="1" stop-color="{MAG}"/></linearGradient>
  <linearGradient id="{q}late" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="{CYAN}"/><stop offset="1" stop-color="#9AEBFF"/></linearGradient>
  <radialGradient id="{q}streak" cx="0.5" cy="0.5" r="0.5">
    <stop offset="0" stop-color="{LIME_HOT}"/><stop offset="0.35" stop-color="{LIME}" stop-opacity="0.85"/><stop offset="1" stop-color="{LIME}" stop-opacity="0"/>
  </radialGradient>
  <radialGradient id="{q}flare" cx="0.5" cy="0.5" r="0.5">
    <stop offset="0" stop-color="#FFFFFF"/><stop offset="0.4" stop-color="{LIME}" stop-opacity="0.6"/><stop offset="1" stop-color="{LIME}" stop-opacity="0"/>
  </radialGradient>
  {hex_pattern(q + "hex", 5, 0.7)}
  <clipPath id="{q}inner"><polygon points="{pts(inner)}"/></clipPath>
  <filter id="{q}glow" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="4"/></filter>
  <filter id="{q}glowS" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="1.6"/></filter>
  <filter id="{q}glowL" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="10"/></filter>'''
    label = ""
    if labels:
        d1, _ = text_d(SEGOE, "EARLY", 13, early[3][0] + 2, early[3][1] - 8, 2.6)
        d2, _ = text_d(SEGOE, "LATE", 13, late[3][0] - 2, late[3][1] + 18, 2.6, anchor="end")
        label = f'<path d="{d1}" fill="#FF9ADB"/><path d="{d2}" fill="#9AEBFF"/>'
    line = [(4, cy - t / 2), (252, cy - t / 2), (252, cy + t / 2), (4, cy + t / 2)]
    body = f'''
  <polygon points="{pts(plate)}" fill="#05070A" opacity="0.6" transform="translate(0 3)" filter="url(#{q}glowS)"/>
  <polygon points="{pts(plate)}" fill="url(#{q}chrome)"/>
  <polygon points="{pts(plate)}" fill="none" stroke="#FFFFFF" stroke-opacity="0.65" stroke-width="1.2"/>
  <polygon points="{pts(inner)}" fill="#05070A" stroke="#05070A" stroke-width="5"/>
  <polygon points="{pts(inner)}" fill="url(#{q}panel)"/>
  <g clip-path="url(#{q}inner)">
    <rect width="256" height="256" fill="url(#{q}hex)" opacity="0.13"/>
    <ellipse cx="128" cy="236" rx="120" ry="60" fill="{VIOLET}" opacity="0.25" filter="url(#{q}glowL)"/>
    <polygon points="{pts(inner)}" fill="url(#{q}gloss)"/>
    <polygon points="{pts(early)}" fill="url(#{q}early)" opacity="0.8" filter="url(#{q}glow)"/>
    <polygon points="{pts(late)}" fill="url(#{q}late)" opacity="0.8" filter="url(#{q}glow)"/>
    <polygon points="{pts(early)}" fill="url(#{q}early)" stroke="#FFFFFF" stroke-opacity="0.6" stroke-width="1.2"/>
    <polygon points="{pts(late)}" fill="url(#{q}late)" stroke="#FFFFFF" stroke-opacity="0.6" stroke-width="1.2"/>
  </g>
  {label}
  <polygon points="{pts(inner)}" fill="none" stroke="{LIME}" stroke-width="3" filter="url(#{q}glowS)"/>
  <polygon points="{pts(inner)}" fill="none" stroke="{LIME}" stroke-width="1.6"/>
  <polygon points="{pts(line)}" fill="{LIME}" filter="url(#{q}glow)"/>
  <polygon points="{pts(line)}" fill="{LIME}"/>
  <ellipse cx="128" cy="{cy}" rx="127" ry="11" fill="url(#{q}streak)" opacity="0.35"/>
  <ellipse cx="128" cy="{cy}" rx="127" ry="2.2" fill="url(#{q}streak)"/>
  <ellipse cx="128" cy="{cy}" rx="18" ry="18" fill="url(#{q}flare)" opacity="0.8"/>
  <ellipse cx="128" cy="{cy}" rx="1.6" ry="16" fill="url(#{q}flare)"/>'''
    return defs, body


def doc(w, h, defs, body, title):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">\n'
            f'<title>{title}</title>\n<defs>{defs}\n</defs>{body}\n</svg>\n')


def logo_main(labels=True):
    defs, body = plate_group(labels)
    return doc(256, 256, defs, body, TITLE)


def logo_32():
    """32 px grid: no labels or mesh, 1 px lime border, 2 px judgment line."""
    L, T, R, B = 1, 2, 31, 30
    plate = octagon(L, T, R, B, 8, 2.5)
    inner = inset_octagon(L, T, R, B, 8, 2.5, 2)
    early = chip(8, 14, 8, 4)
    late = mirror(early, 16)
    defs = f'''
  <linearGradient id="chrome" x1="0" y1="0" x2="1" y2="1">{CHROME_STOPS}
  </linearGradient>
  <linearGradient id="panel" x1="0" y1="0" x2="0.4" y2="1"><stop offset="0" stop-color="#132131"/><stop offset="0.55" stop-color="#080C12"/><stop offset="1" stop-color="#1E0E2C"/></linearGradient>
  <filter id="glow" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="0.8"/></filter>'''
    body = f'''
  <polygon points="{pts(plate)}" fill="url(#chrome)"/>
  <polygon points="{pts(inner)}" fill="url(#panel)"/>
  <polygon points="{pts(inset_octagon(L, T, R, B, 8, 2.5, 2.5))}" fill="none" stroke="{LIME}" stroke-width="1"/>
  <polygon points="{pts(early)}" fill="{MAG}"/>
  <polygon points="{pts(late)}" fill="{CYAN}"/>
  <rect x="0" y="15" width="32" height="2" fill="{LIME}" filter="url(#glow)"/>
  <rect x="0" y="15" width="32" height="2" fill="{LIME}"/>'''
    return doc(32, 32, defs, body, TITLE)


def logo_24():
    L, T, R, B = 1, 2, 23, 22
    plate = octagon(L, T, R, B, 6, 2)
    inner = inset_octagon(L, T, R, B, 6, 2, 1.5)
    early = [(6, 10), (11, 10), (12, 7), (7, 7)]
    late = mirror(early, 12)
    defs = '''
  <linearGradient id="chrome" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="0.5" stop-color="#7E8994"/><stop offset="1" stop-color="#D5DCE3"/></linearGradient>'''
    body = f'''
  <polygon points="{pts(plate)}" fill="url(#chrome)"/>
  <polygon points="{pts(inner)}" fill="#0A0E14"/>
  <polygon points="{pts(early)}" fill="{MAG}"/>
  <polygon points="{pts(late)}" fill="{CYAN}"/>
  <rect x="0" y="11" width="24" height="2" fill="{LIME}"/>'''
    return doc(24, 24, defs, body, TITLE)


def logo_16():
    defs = '''
  <linearGradient id="chrome" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="0.5" stop-color="#7E8994"/><stop offset="1" stop-color="#D5DCE3"/></linearGradient>'''
    body = f'''
  <polygon points="4.5,1 14.5,1 15,1.5 15,11.5 11.5,15 1.5,15 1,14.5 1,4.5" fill="url(#chrome)"/>
  <polygon points="5,2 14,2 14,11 11,14 2,14 2,5" fill="#0A0E14"/>
  <rect x="3" y="4" width="5" height="2" fill="{MAG}"/>
  <rect x="8" y="10" width="5" height="2" fill="{CYAN}"/>
  <rect x="0" y="7" width="16" height="2" fill="{LIME}"/>'''
    return doc(16, 16, defs, body, TITLE)


def is_cjk(text):
    return any(ord(c) >= 0x2E80 for c in text)


def wordmark(text, large):
    """Font, size, tracking and glyph height above the baseline for one banner line."""
    if is_cjk(text):
        return (NOTO, 96, 10, 0.88 * 96) if large else (NOTO, 30, 12, 0.88 * 30)
    return (SEGOE, 84, 5, 0.70 * 84) if large else (SEGOE, 24, 9.6, 0.70 * 24)


def banner(title=TITLE, subtitle=SUBTITLE):
    """README header: mark plus wordmark on a dark panel; the judgment line runs on as a long streak."""
    W, H = 1280, 360
    mark = 256
    gap = 52
    tf, ts, tt, th = wordmark(title, True)
    sf, ss, st, sh = wordmark(subtitle, False)
    _, title_w = text_d(tf, title, ts, 0, 0, tt)
    _, sub_w = text_d(sf, subtitle, ss, 0, 0, st)
    total = mark + gap + max(title_w, sub_w)
    mx = (W - total) / 2
    tx = mx + mark + gap
    my = (H - mark) / 2
    line_y = my + 128
    title_y, sub_y = line_y - 26, line_y + 26 + sh
    cn, _ = text_d(tf, title, ts, tx, title_y, tt)
    en, _ = text_d(sf, subtitle, ss, tx + 4, sub_y, st)
    pdefs, pbody = plate_group(prefix="m")
    defs = pdefs + f'''
  <linearGradient id="bg" x1="0" y1="0" x2="0" y2="1">
    <stop offset="0" stop-color="#0D2433"/><stop offset="0.55" stop-color="#0A101A"/><stop offset="1" stop-color="#2A1640"/>
  </linearGradient>
  <radialGradient id="vig" cx="0.5" cy="0.5" r="0.75">
    <stop offset="0.6" stop-color="#000000" stop-opacity="0"/><stop offset="1" stop-color="#000000" stop-opacity="0.45"/>
  </radialGradient>
  {hex_pattern("bhex", 9, 0.8)}
  <clipPath id="card"><rect width="{W}" height="{H}" rx="20"/></clipPath>
  <linearGradient id="cn" gradientUnits="userSpaceOnUse" x1="0" y1="{num(title_y - th)}" x2="0" y2="{num(title_y)}">
    <stop offset="0" stop-color="#F6FFD8"/><stop offset="0.46" stop-color="#D8FA80"/><stop offset="0.54" stop-color="#9BD033"/><stop offset="1" stop-color="{LIME}"/>
  </linearGradient>
  <linearGradient id="en" gradientUnits="userSpaceOnUse" x1="0" y1="{num(sub_y - sh)}" x2="0" y2="{num(sub_y)}">
    <stop offset="0" stop-color="#FFFFFF"/><stop offset="0.48" stop-color="#C9D2DA"/><stop offset="0.52" stop-color="#6D7884"/><stop offset="1" stop-color="#E4EAF0"/>
  </linearGradient>
  <linearGradient id="trail" gradientUnits="userSpaceOnUse" x1="{num(mx)}" y1="0" x2="{W}" y2="0">
    <stop offset="0" stop-color="{LIME}" stop-opacity="0.9"/><stop offset="0.75" stop-color="{LIME}" stop-opacity="0.35"/><stop offset="1" stop-color="{LIME}" stop-opacity="0"/>
  </linearGradient>
  <filter id="title" x="-10%" y="-40%" width="120%" height="180%">
    <feMorphology in="SourceAlpha" operator="dilate" radius="1.6" result="thick"/>
    <feFlood flood-color="#0B1606"/><feComposite in2="thick" operator="in" result="edge"/>
    <feGaussianBlur in="SourceAlpha" stdDeviation="9" result="blur"/>
    <feFlood flood-color="{LIME}" flood-opacity="0.42"/><feComposite in2="blur" operator="in" result="halo"/>
    <feMerge><feMergeNode in="halo"/><feMergeNode in="edge"/><feMergeNode in="SourceGraphic"/></feMerge>
  </filter>'''
    body = f'''
  <g clip-path="url(#card)">
    <rect width="{W}" height="{H}" fill="url(#bg)"/>
    <rect width="{W}" height="{H}" fill="url(#bhex)" opacity="0.06"/>
    <rect width="{W}" height="{H}" fill="url(#vig)"/>
    <rect x="{num(mx + 128)}" y="{num(line_y - 1.5)}" width="{num(W - mx - 128)}" height="3" fill="url(#trail)"/>
    <ellipse cx="{num(W / 2)}" cy="{num(line_y)}" rx="{W / 2}" ry="1.2" fill="{LIME}" opacity="0.25"/>
    <g transform="translate({num(mx)} {num(my)})">{pbody}
    </g>
    <path d="{cn}" fill="url(#cn)" filter="url(#title)"/>
    <path d="{en}" fill="url(#en)"/>
  </g>
  <rect x="0.75" y="0.75" width="{W - 1.5}" height="{H - 1.5}" rx="19.25" fill="none" stroke="#FFFFFF" stroke-opacity="0.08" stroke-width="1.5"/>'''
    return doc(W, H, defs, body, f"{title} {subtitle}")


def source_for(size):
    """Small sizes use their own pixel-aligned drawings; labels appear from 128 px up."""
    if size <= 20:
        return "logo-16.svg"
    if size <= 24:
        return "logo-24.svg"
    if size <= 48:
        return "logo-32.svg"
    if size <= 96:
        return "logo-64.svg"
    return "logo.svg"


def render(context, work, svg, width, height):
    """Render one SVG to a transparent PNG of exactly width x height CSS pixels."""
    page_file = work / "render.html"
    page_file.write_text(
        '<html><body style="margin:0;background:transparent">'
        f'<img id="art" src="{(HERE / svg).as_uri()}" width="{width}" height="{height}" style="display:block">'
        "</body></html>",
        encoding="utf-8",
    )
    page = context.new_page()
    try:
        page.goto(page_file.as_uri(), timeout=TIMEOUT_MS)
        page.wait_for_function("document.getElementById('art').complete", timeout=TIMEOUT_MS)
        if not page.evaluate("document.getElementById('art').naturalWidth"):
            raise RuntimeError(f"{svg} could not be loaded")
        return page.locator("#art").screenshot(omit_background=True, timeout=TIMEOUT_MS)
    finally:
        page.close()


def dib(png):
    """32-bit BMP icon image (BGRA rows bottom-up, then the 1-bit AND mask) for the small icon sizes."""
    image = Image.open(io.BytesIO(png)).convert("RGBA")
    w, h = image.size
    bgra = image.tobytes("raw", "BGRA")
    alpha = image.getchannel("A").tobytes()
    color = b"".join(bgra[y * w * 4:(y + 1) * w * 4] for y in range(h - 1, -1, -1))
    stride = (w + 31) // 32 * 4
    mask = bytearray()
    for y in range(h - 1, -1, -1):
        row = bytearray(stride)
        for x in range(w):
            if alpha[y * w + x] < 128:
                row[x // 8] |= 0x80 >> (x % 8)
        mask += row
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(color) + len(mask), 0, 0, 0, 0)
    return header + color + bytes(mask)


def write_icon(images):
    """images: list of (size, png bytes). Sizes from 64 px are stored as PNG to keep the file small, smaller ones as BMP."""
    blobs = [(size, png if size >= 64 else dib(png)) for size, png in images]
    offset = 6 + 16 * len(blobs)
    out = bytearray(struct.pack("<HHH", 0, 1, len(blobs)))
    for size, blob in blobs:
        out += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    for _, blob in blobs:
        out += blob
    ICON.write_bytes(bytes(out))


def main():
    svgs = {"logo.svg": logo_main(), "logo-64.svg": logo_main(False), "logo-32.svg": logo_32(),
            "logo-24.svg": logo_24(), "logo-16.svg": logo_16(), "banner.svg": banner()}
    for name, text in svgs.items():
        (HERE / name).write_text(text, encoding="utf-8", newline="\n")
    print(f"{len(svgs)} SVG files in {HERE.relative_to(HERE.parent.parent)}")
    PNG_DIR.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp, sync_playwright() as p:
        work = pathlib.Path(tmp)
        try:
            browser = p.chromium.launch(channel="msedge", headless=True, args=RENDER_ARGS)
        except PlaywrightError as e:
            sys.exit(f"Microsoft Edge could not be started by Playwright: {e}")
        try:
            one = browser.new_context(device_scale_factor=1)
            rendered = {size: render(one, work, source_for(size), size, size) for size in sorted(set(ICON_SIZES) | set(PNG_SIZES))}
            two = browser.new_context(device_scale_factor=2)
            banner_png = render(two, work, *BANNER)
        finally:
            browser.close()
    for size in PNG_SIZES:
        (PNG_DIR / f"logo-{size}.png").write_bytes(rendered[size])
    (PNG_DIR / "banner.png").write_bytes(banner_png)
    write_icon([(size, rendered[size]) for size in ICON_SIZES])
    print(f"{len(PNG_SIZES)} logo PNGs and banner.png in {PNG_DIR.relative_to(HERE.parent.parent)}")
    print(f"{ICON.relative_to(HERE.parent.parent)}: {', '.join(map(str, ICON_SIZES))} px, {ICON.stat().st_size // 1024} KB")


if __name__ == "__main__":
    main()
