"""Generate the LCF100-DT device overlay for the original E217 cab panel.

The real-device reference photo in Assets/Reference was used to measure the
layout (dial, lamp row, mode switch, buzzer position and separate PSD unit).
The final face is redrawn cleanly at those coordinates.  All textures use
power-of-two dimensions: the main unit is 1024x1024, the separate PSD
indicator is 512x512, and the needle images are 512x512 / 256x256.

Run with the bundled Python (Pillow):
    python scripts/make_device_overlay.py
"""

from __future__ import annotations

import math
import os
import struct
import wave

from PIL import Image, ImageDraw, ImageFilter, ImageFont


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Assets", "Device")
PANEL_TXT = os.path.join(OUT, "overlay_panel.txt")

# Physical on-screen design size of the device overlay at the chosen E217
# panel location (calibrated against the E217 panel camera).
PHYS_W, PHYS_H = 530, 480
SS = 3
DESIGN_W, DESIGN_H = PHYS_W * SS, PHYS_H * SS

# BVE textures must have power-of-two dimensions; non-POT textures are
# silently resampled and appear compressed.  All generated textures use POT
# canvases: the device face is 1024x1024 and needles are 512x512/256x256.
BASE_W, BASE_H = 1024, 1024
CONTENT_W, CONTENT_H = 1024, 928
CONTENT_TOP = 48

# E217 panel-space placement.
OVERLAY_X, OVERLAY_Y = 1050, 1900
# Needle pivots (E217 panel coordinates), calibrated with the 1024x1024 POT
# base at Location (1050,1900): screen = (0.4863*X-40.6, 0.4902*Y-679.4).
DIAL_NEEDLE_LOC = (1319, 2246)
KNOB_NEEDLE_LOC = (1208, 2671)

# BVE needle dynamics. NaturalFreq is the natural angular frequency [rad/s];
# real BVE cab gauges typically use 6-13 rad/s.  DampingRatio < 1 gives the
# arrival overshoot of a moving-coil gauge: (8 rad/s, 0.65) ~ 6.8% overshoot,
# damped period ~ 1.0 s, so the swing is visible and slow like a real gauge.
NEEDLE_NATURAL_FREQ = 8
NEEDLE_DAMPING_RATIO = 0.65

# The rotary mode selector is a detent switch, not a spring gauge: its pointer
# must snap to one of the four positions without ringing.  ats308 still carries
# exactly one of the four integers 0..3 (EUM / 0 / RM / CM).
MODE_NEEDLE_NATURAL_FREQ = 100
MODE_NEEDLE_DAMPING_RATIO = 1.0

CN_FONT = r"C:\Windows\Fonts\msyh.ttc"
CN_BOLD = r"C:\Windows\Fonts\msyhbd.ttc"
NUM_FONT = r"C:\Windows\Fonts\arialbd.ttf"

GREEN = (46, 220, 110)
RED = (255, 64, 64)
AMBER = (255, 176, 34)
BLUE = (66, 156, 255)
CYAN = (54, 220, 232)

DISC_CENTER = (139, 153)
DIAL_RADIUS = 88
KNOB_CENTER = (80, 378)

# Main ATP unit lamps (design coordinates in the 530x480 main layout).
# (key, label, subject, colour, centre, radius, is_photo_lamp)
MAIN_LAMPS = [
    ("run", "运行", "ats302", GREEN, (58, 295), 17, True),
    ("zero", "零目标速度", "ats303", RED, (124, 295), 17, True),
    ("overspeed", "超速报警", "ats304", AMBER, (190, 295), 17, True),
    ("atpfault", "ATP 故障", "ats306", RED, (190, 365), 17, True),
    ("codevalid", "ATP 码有效", "ats307", BLUE, (190, 436), 17, True),
    ("buzzer", "超速蜂鸣", "ats305", AMBER, (295, 295), 13, False),
    ("doorenable", "开门允许", "ats313", GREEN, (295, 378), 13, False),
]

# Separate platform-door indicator (design coordinates in a 280x220 layout).
PSD_LAMPS = [
    ("psdrun", "站台门运行", "ats309", GREEN, (80, 95), 15, False),
    ("psdalign", "站台门停准", "ats310", GREEN, (200, 95), 15, False),
    ("psdcomm", "站台门通信", "ats311", CYAN, (80, 160), 15, False),
    ("psdfault", "站台门故障", "ats312", RED, (200, 160), 15, False),
]
PSD_W, PSD_H = 280, 220
PSD_W_SRC, PSD_H_SRC = 512, 512
PSD_LOCATION = (2700, 2050)


def font(path: str, size: float) -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(path, max(1, int(round(size * SS))))


def text_center(d: ImageDraw.ImageDraw, cx: float, y: float, text: str,
                fnt: ImageFont.FreeTypeFont, fill: tuple[int, int, int, int],
                shadow: bool = False) -> None:
    bbox = d.textbbox((0, 0), text, font=fnt)
    x = cx * SS - (bbox[2] - bbox[0]) / 2 - bbox[0]
    yy = y * SS - bbox[1]
    if shadow:
        d.text((x + 2, yy + 2), text, font=fnt, fill=(0, 0, 0, 190))
    d.text((x, yy), text, font=fnt, fill=fill)


def content_to_pot(design: Image.Image) -> Image.Image:
    """Uniformly scale the 530x480 design into a 1024x1024 POT texture."""
    content = design.resize((CONTENT_W, CONTENT_H), Image.LANCZOS)
    canvas = Image.new("RGBA", (BASE_W, BASE_H), (0, 0, 0, 0))
    canvas.paste(content, (0, CONTENT_TOP))
    return canvas


def psd_to_pot(design: Image.Image) -> Image.Image:
    """Scale the 280x220 PSD indicator design into a 512x512 POT texture."""
    content = design.resize((PSD_W_SRC, 402), Image.LANCZOS)
    canvas = Image.new("RGBA", (PSD_W_SRC, PSD_H_SRC), (0, 0, 0, 0))
    canvas.paste(content, (0, 55))
    return canvas


def draw_dial_base(d: ImageDraw.ImageDraw) -> None:
    cx, cy = DISC_CENTER
    # Speedometer bezel rings.
    d.ellipse([(cx - 101) * SS, (cy - 101) * SS, (cx + 101) * SS, (cy + 101) * SS],
              fill=(7, 10, 13, 255), outline=(42, 48, 54, 255), width=2 * SS)
    d.ellipse([(cx - 96) * SS, (cy - 96) * SS, (cx + 96) * SS, (cy + 96) * SS],
              fill=(24, 28, 32, 255), outline=(86, 92, 98, 255), width=SS)
    # Clean, readable replacement for the blurry photo dial interior.
    d.ellipse([(cx - DIAL_RADIUS) * SS, (cy - DIAL_RADIUS) * SS,
               (cx + DIAL_RADIUS) * SS, (cy + DIAL_RADIUS) * SS],
              fill=(10, 14, 18, 255), outline=(96, 104, 112, 255), width=3 * SS // 2)
    d.arc([(cx - 78) * SS, (cy - 78) * SS, (cx + 78) * SS, (cy + 78) * SS],
          start=-225, end=45, fill=(105, 116, 126, 255), width=2 * SS)

    tick_font = font(NUM_FONT, 8.6)
    for kmh in range(0, 101, 5):
        angle = -135.0 + 270.0 * kmh / 100.0
        rad = math.radians(angle)
        major = kmh % 10 == 0
        r0 = 68.0 if major else 73.0
        r1 = 78.0
        x0 = cx + r0 * math.sin(rad)
        y0 = cy - r0 * math.cos(rad)
        x1 = cx + r1 * math.sin(rad)
        y1 = cy - r1 * math.cos(rad)
        d.line([x0 * SS, y0 * SS, x1 * SS, y1 * SS],
               fill=(226, 230, 234, 255) if major else (140, 146, 152, 255),
               width=(3 if major else 2) * SS // 2)
        if kmh % 20 == 0:
            tx = cx + 91.0 * math.sin(rad)
            ty = cy - 91.0 * math.cos(rad)
            text = str(kmh)
            bbox = d.textbbox((0, 0), text, font=tick_font)
            d.text((tx * SS - (bbox[2] - bbox[0]) / 2 - bbox[0],
                    ty * SS - (bbox[3] - bbox[1]) / 2 - bbox[1]),
                   text, font=tick_font, fill=(230, 234, 238, 255))

    text_center(d, cx, 180, "km/h", font(CN_BOLD, 8.6), (228, 232, 236, 255))

    # Green backlit plate below the dial (decorative, like the photographed unit).
    d.rounded_rectangle([(cx - 21) * SS, 197 * SS, (cx + 21) * SS, 219 * SS],
                        radius=3 * SS, fill=(64, 172, 108, 255), outline=(26, 82, 56, 255), width=SS)
    text_center(d, cx, 203, "LCF100-DT", font(NUM_FONT, 5.0), (232, 250, 238, 255))


def draw_screw(d: ImageDraw.ImageDraw, cx: float, cy: float, radius: float = 4.2) -> None:
    d.ellipse([(cx - radius) * SS, (cy - radius) * SS, (cx + radius) * SS, (cy + radius) * SS],
              fill=(132, 138, 144, 255), outline=(46, 52, 58, 255), width=SS)
    d.line([(cx - radius * 0.55) * SS, (cy - radius * 0.55) * SS,
            (cx + radius * 0.55) * SS, (cy + radius * 0.55) * SS], fill=(48, 54, 60, 255), width=SS)


def draw_atp_housing(d: ImageDraw.ImageDraw) -> None:
    # Redrawn black equipment case matching the reference unit's proportions.
    d.rounded_rectangle([0, 0, 250 * SS, 480 * SS], radius=9 * SS,
                        fill=(12, 17, 22, 255), outline=(48, 56, 64, 255), width=2 * SS)
    d.rounded_rectangle([5 * SS, 5 * SS, 245 * SS, 475 * SS], radius=6 * SS,
                        fill=(15, 21, 27, 255), outline=(28, 35, 43, 255), width=SS)
    # Top bevel highlight and side shading.
    d.line([14 * SS, 9 * SS, 236 * SS, 9 * SS], fill=(64, 74, 84, 255), width=SS)
    d.line([9 * SS, 14 * SS, 9 * SS, 466 * SS], fill=(34, 42, 50, 255), width=SS)
    for x, y in [(15, 15), (235, 15), (15, 465), (235, 465)]:
        draw_screw(d, x, y)


def draw_atp_lamp_bases(d: ImageDraw.ImageDraw) -> None:
    for _key, _label, _subject, color, (cx, cy), radius, is_photo in MAIN_LAMPS:
        if is_photo:
            draw_off_lamp(d, cx, cy, radius, color)

    label_font = font(CN_BOLD, 8.4)
    # Align the three top lamps and the right-hand lamp column on a clean grid.
    text_center(d, 58, 322, "运行", label_font, (232, 238, 244, 255))
    text_center(d, 124, 322, "零目标速度", font(CN_BOLD, 7.9), (232, 238, 244, 255))
    text_center(d, 190, 322, "超速报警", label_font, (232, 238, 244, 255))
    text_center(d, 190, 387, "ATP 故障", font(CN_BOLD, 7.9), (232, 238, 244, 255))
    text_center(d, 190, 457, "ATP 码有效", font(CN_BOLD, 7.3), (232, 238, 244, 255))
    text_center(d, 80, 454, "LCF100-DT", font(NUM_FONT, 6.4), (120, 136, 152, 255))


def draw_mode_plate(d: ImageDraw.ImageDraw) -> None:
    # Crisp replacement for the photographed rotary-switch plate, so the mode
    # positions can be read and a BVE knob needle can rotate over it.
    d.rounded_rectangle([28 * SS, 334 * SS, 133 * SS, 432 * SS], radius=6 * SS,
                        fill=(226, 224, 218, 255), outline=(60, 66, 72, 255), width=SS)
    cx, cy = KNOB_CENTER
    d.ellipse([(cx - 22) * SS, (cy - 22) * SS, (cx + 22) * SS, (cy + 22) * SS],
              fill=(31, 35, 40, 255), outline=(110, 114, 118, 255), width=SS)
    label_font = font(CN_BOLD, 7.0)
    for text, angle in [("EUM", -90), ("0", -32), ("RM", 32), ("CM", 90)]:
        rad = math.radians(angle)
        tx = cx + 35.0 * math.sin(rad)
        ty = cy - 35.0 * math.cos(rad)
        text_center(d, tx, ty - 4.0, text, label_font, (24, 26, 30, 255))
    text_center(d, cx, 407, "模式开关", font(CN_BOLD, 6.8), (35, 38, 42, 255))
    text_center(d, cx, 419, "[  ] 旋转", font(CN_FONT, 5.8), (70, 74, 80, 255))


def draw_off_lamp(d: ImageDraw.ImageDraw, cx: float, cy: float, radius: float,
                  color: tuple[int, int, int]) -> None:
    d.ellipse([(cx - radius - 4) * SS, (cy - radius - 4) * SS,
               (cx + radius + 4) * SS, (cy + radius + 4) * SS],
              fill=(206, 210, 216, 255), outline=(70, 76, 84, 255), width=SS)
    dark = tuple(int(v * 0.32) for v in color)
    d.ellipse([(cx - radius) * SS, (cy - radius) * SS,
               (cx + radius) * SS, (cy + radius) * SS],
              fill=dark + (255,), outline=(72, 78, 86, 255), width=SS)


def draw_buzzer_base(d: ImageDraw.ImageDraw) -> None:
    # The real cab has the overspeed-buzzer lamp just to the right of the ATP
    # unit (the user's annotated reference photo marks this position).
    d.rounded_rectangle([258 * SS, 262 * SS, 332 * SS, 334 * SS], radius=6 * SS,
                        fill=(10, 14, 19, 255), outline=(46, 54, 64, 255), width=SS)
    draw_off_lamp(d, 295, 295, 13, AMBER)
    text_center(d, 295, 316, "超速蜂鸣", font(CN_BOLD, 7.6), (230, 236, 242, 255))


def draw_door_enable_base(d: ImageDraw.ImageDraw) -> None:
    # CASCO example's door-open-allowed lamp (door enable or bypass).
    d.rounded_rectangle([258 * SS, 345 * SS, 332 * SS, 417 * SS], radius=6 * SS,
                        fill=(10, 14, 19, 255), outline=(46, 54, 64, 255), width=SS)
    draw_off_lamp(d, 295, 378, 13, GREEN)
    text_center(d, 295, 399, "开门允许", font(CN_BOLD, 7.6), (230, 236, 242, 255))


def build_psd_base() -> None:
    # Separate platform-door indicator, matching the small unit at the right
    # of the reference photo; drawn on its own 512x512 POT texture.
    design = Image.new("RGBA", (PSD_W * SS, PSD_H * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(design)
    d.rounded_rectangle([0, 0, PSD_W * SS, PSD_H * SS], radius=10 * SS,
                        fill=(10, 14, 19, 255), outline=(46, 54, 64, 255), width=2 * SS)
    d.rounded_rectangle([10 * SS, 10 * SS, (PSD_W - 10) * SS, 36 * SS], radius=4 * SS,
                        fill=(64, 172, 108, 255), outline=(28, 88, 60, 255), width=SS)
    text_center(d, PSD_W / 2, 14, "站台门指示器", font(CN_BOLD, 11.0), (232, 250, 238, 255))
    d.line([14 * SS, 46 * SS, (PSD_W - 14) * SS, 46 * SS], fill=(44, 54, 64, 255), width=SS)
    for _key, label, _subject, color, (cx, cy), radius, _is_photo in PSD_LAMPS:
        draw_off_lamp(d, cx, cy, radius, color)
        text_center(d, cx, cy + 23, label, font(CN_BOLD, 9.2), (232, 238, 244, 255))
    psd_to_pot(design).save(os.path.join(OUT, "psd_base.png"))


def build_base() -> None:
    design = Image.new("RGBA", (DESIGN_W, DESIGN_H), (0, 0, 0, 0))
    d = ImageDraw.Draw(design)
    draw_atp_housing(d)
    draw_dial_base(d)
    draw_atp_lamp_bases(d)
    draw_mode_plate(d)
    draw_buzzer_base(d)
    draw_door_enable_base(d)

    content_to_pot(design).save(os.path.join(OUT, "device_base.png"))


def lamp_lit_image(key: str, color: tuple[int, int, int], center: tuple[int, int], radius: float,
                   design_w: int, design_h: int, transform, filename: str) -> None:
    design = Image.new("RGBA", (design_w * SS, design_h * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(design)
    cx, cy = center
    # Soft outer glow.
    glow = Image.new("RGBA", (design_w * SS, design_h * SS), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    for r in range(int(radius + 13), int(radius + 4), -1):
        alpha = int(22 * (1 - (r - radius - 4) / 9.0))
        gd.ellipse([(cx - r) * SS, (cy - r) * SS, (cx + r) * SS, (cy + r) * SS],
                   fill=color + (max(6, alpha),))
    glow = glow.filter(ImageFilter.GaussianBlur(2.2 * SS))
    design.alpha_composite(glow)
    d = ImageDraw.Draw(design)
    d.ellipse([(cx - radius - 4) * SS, (cy - radius - 4) * SS,
               (cx + radius + 4) * SS, (cy + radius + 4) * SS],
              fill=(222, 226, 230, 255), outline=(92, 98, 106, 255), width=SS)
    d.ellipse([(cx - radius) * SS, (cy - radius) * SS,
               (cx + radius) * SS, (cy + radius) * SS],
              fill=color + (255,), outline=(255, 255, 255, 255), width=SS)
    d.ellipse([(cx - radius * 0.72) * SS, (cy - radius * 0.76) * SS,
               (cx + radius * 0.28) * SS, (cy + radius * 0.22) * SS],
              fill=tuple(min(255, int(v * 0.55 + 125)) for v in color) + (165,))
    d.ellipse([(cx - radius * 0.48) * SS, (cy - radius * 0.54) * SS,
               (cx - radius * 0.05) * SS, (cy - radius * 0.08) * SS],
              fill=(255, 255, 255, 180))
    transform(design).save(os.path.join(OUT, filename))


def supersampled(size: tuple[int, int], scale: int = 4) -> tuple[Image.Image, ImageDraw.ImageDraw]:
    img = Image.new("RGBA", (size[0] * scale, size[1] * scale), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def make_actual_needle() -> None:
    # Pivot at the image centre (BVE places Origin at Location reliably for
    # centre-origin needle images, as verified with the mode knob).
    w, h = 512, 512
    px, py = 256, 256
    length = 153
    sc = 4
    img, d = supersampled((w, h), sc)
    d.polygon([(px * sc, (py - length) * sc),
               ((px + 5) * sc, (py - 9) * sc),
               (px * sc, (py + 6) * sc),
               ((px - 5) * sc, (py - 9) * sc)], fill=(250, 205, 24, 255))
    # Red tip, like the photographed pointer.
    d.polygon([(px * sc, (py - length) * sc),
               ((px + 4) * sc, (py - length + 23) * sc),
               ((px - 4) * sc, (py - length + 23) * sc)], fill=(248, 66, 42, 255))
    d.line([(px - 1.5) * sc, (py - 20) * sc, (px - 1.5) * sc, (py - length + 28) * sc],
           fill=(255, 246, 170, 170), width=sc)
    d.ellipse([(px - 11) * sc, (py - 11) * sc, (px + 11) * sc, (py + 11) * sc],
              fill=(24, 26, 30, 255), outline=(250, 205, 24, 255), width=2 * sc)
    d.ellipse([(px - 4) * sc, (py - 4) * sc, (px + 4) * sc, (py + 4) * sc], fill=(250, 205, 24, 255))
    img.resize((w, h), Image.LANCZOS).save(os.path.join(OUT, "needle_actual.png"))


def make_target_needle() -> None:
    # Short orange target marker near the rim, with its pivot at image centre.
    w, h = 512, 512
    px, py = 256, 256
    sc = 4
    img, d = supersampled((w, h), sc)
    # Marker spans physical radius ~72..84 (source 147..171 at ~0.49 px/px).
    outer_y = py - 171
    inner_y = py - 147
    d.polygon([(px * sc, outer_y * sc),
               ((px + 10) * sc, (outer_y + 10) * sc),
               ((px + 7) * sc, inner_y * sc),
               ((px - 7) * sc, inner_y * sc),
               ((px - 10) * sc, (outer_y + 10) * sc)], fill=(255, 92, 48, 255))
    d.line([(px * sc, (outer_y + 4) * sc), (px * sc, (inner_y - 2) * sc)], fill=(255, 220, 160, 170), width=sc)
    img.resize((w, h), Image.LANCZOS).save(os.path.join(OUT, "needle_target.png"))


def make_mode_needle() -> None:
    w, h = 256, 256
    px, py = 128, 128
    sc = 4
    img, d = supersampled((w, h), sc)
    d.ellipse([(px - 45) * sc, (py - 45) * sc, (px + 45) * sc, (py + 45) * sc],
              fill=(24, 27, 31, 255), outline=(92, 96, 100, 255), width=3 * sc)
    d.line([(px * sc, (py - 8) * sc), (px * sc, (py - 37) * sc)], fill=(244, 246, 248, 255), width=7 * sc)
    d.ellipse([(px - 8) * sc, (py - 8) * sc, (px + 8) * sc, (py + 8) * sc],
              fill=(232, 234, 236, 255))
    img.resize((w, h), Image.LANCZOS).save(os.path.join(OUT, "needle_mode.png"))


def write_panel_block() -> None:
    dial_loc = DIAL_NEEDLE_LOC
    knob_loc = KNOB_NEEDLE_LOC
    lines = [
        "; ==== LCF100-DT device overlay (BEGIN) ====",
        "; Generated by scripts/make_device_overlay.py.  Do not edit by hand.",
        "[PilotLamp]",
        "Subject = true",
        f"Location = {OVERLAY_X},{OVERLAY_Y}",
        r"DaytimeImage = LCF100\device_base.png",
        r"NighttimeImage = LCF100\device_base.png",
        "Layer = 20",
        "",
    ]
    for i, (key, _label, subject, _color, _center, _radius, _photo) in enumerate(MAIN_LAMPS):
        lines += [
            "[PilotLamp]",
            f"Subject = {subject}",
            f"Location = {OVERLAY_X},{OVERLAY_Y}",
            f"DaytimeImage = LCF100\\lit_{key}.png",
            f"NighttimeImage = LCF100\\lit_{key}.png",
            f"Layer = {21 + i}",
            "",
        ]
    lines += [
        "[PilotLamp]",
        "Subject = true",
        f"Location = {PSD_LOCATION[0]},{PSD_LOCATION[1]}",
        r"DaytimeImage = LCF100\psd_base.png",
        r"NighttimeImage = LCF100\psd_base.png",
        "Layer = 28",
        "",
    ]
    for i, (key, _label, subject, _color, _center, _radius, _photo) in enumerate(PSD_LAMPS):
        lines += [
            "[PilotLamp]",
            f"Subject = {subject}",
            f"Location = {PSD_LOCATION[0]},{PSD_LOCATION[1]}",
            f"DaytimeImage = LCF100\\psd_lit_{key}.png",
            f"NighttimeImage = LCF100\\psd_lit_{key}.png",
            f"Layer = {29 + i}",
            "",
        ]
    lines += [
        "[Needle]",
        "Subject = ats300",
        f"Location = {dial_loc[0]},{dial_loc[1]}",
        r"DaytimeImage = LCF100\needle_target.png",
        r"NighttimeImage = LCF100\needle_target.png",
        "Origin = 256,256",
        "Layer = 41",
        "Radius = 256",
        "InitialAngle = -135",
        "LastAngle = 135",
        "Minimum = 0",
        "Maximum = 1000",
        f"NaturalFreq = {NEEDLE_NATURAL_FREQ}",
        f"DampingRatio = {NEEDLE_DAMPING_RATIO}",
        "StopPin = True",
        "",
        "[Needle]",
        "Subject = ats301",
        f"Location = {dial_loc[0]},{dial_loc[1]}",
        r"DaytimeImage = LCF100\needle_actual.png",
        r"NighttimeImage = LCF100\needle_actual.png",
        "Origin = 256,256",
        "Layer = 42",
        "Radius = 256",
        "InitialAngle = -135",
        "LastAngle = 135",
        "Minimum = 0",
        "Maximum = 1000",
        f"NaturalFreq = {NEEDLE_NATURAL_FREQ}",
        f"DampingRatio = {NEEDLE_DAMPING_RATIO}",
        "StopPin = True",
        "",
        "[Needle]",
        "Subject = ats308",
        f"Location = {knob_loc[0]},{knob_loc[1]}",
        r"DaytimeImage = LCF100\needle_mode.png",
        r"NighttimeImage = LCF100\needle_mode.png",
        "Origin = 128,128",
        "Layer = 43",
        "Radius = 128",
        "InitialAngle = -90",
        "LastAngle = 90",
        "Minimum = 0",
        "Maximum = 3",
        f"NaturalFreq = {MODE_NEEDLE_NATURAL_FREQ}",
        f"DampingRatio = {MODE_NEEDLE_DAMPING_RATIO}",
        "StopPin = True",
        "",
        "; ==== LCF100-DT device overlay (END) ====",
        "",
    ]
    with open(PANEL_TXT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))


def make_buzzer() -> None:
    # 2-second loop: 1.0 s buzzer + 1.0 s silence.  Always regenerate so
    # the deployed WAV stays in sync with the 2 s onboard buzzer period.
    path = os.path.join(ROOT, "Assets", "LCF100Buzzer.wav")
    sr = 44100
    frames = bytearray()
    for i in range(sr * 2):
        t = i / sr
        if t < 1.0:
            env = 1.0
            if t < 0.02:
                env = t / 0.02
            elif t > 0.96:
                env = max(0.0, (1.0 - t) / 0.04)
            sample = 0.32 * env * (math.sin(2 * math.pi * 880 * t)
                                   + 0.35 * math.sin(2 * math.pi * 1760 * t)
                                   + 0.18 * math.sin(2 * math.pi * 2640 * t))
        else:
            sample = 0.0
        frames += struct.pack("<h", int(max(-1.0, min(1.0, sample)) * 32767))
    with wave.open(path, "wb") as wav:
        wav.setnchannels(1)
        wav.setsampwidth(2)
        wav.setframerate(sr)
        wav.writeframes(bytes(frames))


def main() -> None:
    os.makedirs(OUT, exist_ok=True)
    build_base()
    build_psd_base()
    for key, _label, _subject, color, center, radius, _photo in MAIN_LAMPS:
        lamp_lit_image(key, color, center, radius, PHYS_W, PHYS_H, content_to_pot, f"lit_{key}.png")
    for key, _label, _subject, color, center, radius, _photo in PSD_LAMPS:
        lamp_lit_image(key, color, center, radius, PSD_W, PSD_H, psd_to_pot, f"psd_lit_{key}.png")
    make_actual_needle()
    make_target_needle()
    make_mode_needle()
    write_panel_block()
    make_buzzer()
    print("generated device overlay in", OUT)


if __name__ == "__main__":
    main()
