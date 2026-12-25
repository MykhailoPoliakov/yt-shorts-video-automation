"""Optional heading and countdown graphics. The video below the header stays transparent."""

import re

from PIL import Image, ImageDraw, ImageFont


def _font(name, fallback, size):
    try:
        return ImageFont.truetype(name, max(1, round(size)))
    except OSError:
        return ImageFont.truetype(fallback, max(1, round(size)))


def _headline(caption, font, width):
    """Keep the two lines close in width, without leaving a connector at the end."""
    words = caption.split()
    # Avoid building an oversized text mask for a title that cannot fit even
    # across two lines at the minimum font size.
    if not words or font.getlength(caption) * 4 > 2 * width * font.size:
        raise ValueError("Shorten the caption to fit the header.")
    if len(words) == 1:
        return words

    def cost(i):
        a = font.getlength(" ".join(words[:i]))
        b = font.getlength(" ".join(words[i:]))
        penalty = words[i - 1].lower() in {"a", "an", "the", "of", "in", "on", "and", "to", "with"}
        return abs(a - b) + (a + b) * 0.3 * penalty

    split = min(range(1, len(words)), key=cost)
    return [" ".join(words[:split]), " ".join(words[split:])]


def _fit(text, font, width):
    """Shrink long lines; never let a heading or label run off the screen."""
    left, _, right, _ = font.getbbox(text)
    if right - left <= width:
        return font
    size = int(font.size * width / (right - left))
    if size < 4:
        raise ValueError("Shorten the caption or increase the resolution.")
    return font.font_variant(size=size)


def _center(draw, x, y, text, font, color, stroke=0, edge="black"):
    left, top, right, bottom = font.getbbox(text)
    draw.text((round(x - (left + right) / 2), round(y - (top + bottom) / 2)),
              text, font=font, fill=color, stroke_width=stroke, stroke_fill=edge)


def _podium_header(draw, w, h, caption, count, fallback):
    draw.rectangle((0, 0, w, h - 1), fill="#09132F")
    # A small tournament banner above the title, not a second "Top N" in the caption.
    banner = count > 1 and not re.match(r"\s*(top\s*\d+|ranking\b)", caption, re.I)
    if banner:
        x, y = w / 2, h * 0.15
        badge = _font("ariblk.ttf", fallback, min(w * 0.045, h * 0.13))
        title = f"TOP {count}"
        r = badge.getlength(title) / 2 + badge.size * 0.6
        draw.rounded_rectangle((x - r, y - h * 0.09, x + r, y + h * 0.09),
                               radius=h * 0.09, fill="#38E9FF")
        _center(draw, x, y, title, badge, "#07132F")
        for side in (-1, 1):
            for i, length in enumerate((0.075, 0.045)):
                dx = x + side * (r + w * 0.018)
                dy = y + (i - 0.5) * h * 0.046
                draw.line((dx, dy, dx + side * w * length, dy), "#38E9FF", max(1, round(h * 0.018)))

    font = _font("ariblk.ttf", fallback, h * 0.34 if banner else h * 0.42)
    lines = _headline(caption, font, w * 0.90)
    font = _fit(max(lines, key=font.getlength), font, w * 0.90)
    # Measure ink, including descenders, before positioning the shadows.
    top = h * (0.29 if banner else 0.055)
    heights = [bottom - y for _, y, _, bottom in map(font.getbbox, lines)]
    gap = font.size * 0.23
    total = sum(heights) + gap * (len(lines) - 1)
    ratio = (h * 0.93 - top) / max(1, total)
    if ratio < 1:
        font = font.font_variant(size=max(1, int(font.size * ratio)))
        heights = [bottom - y for _, y, _, bottom in map(font.getbbox, lines)]
        gap = font.size * 0.23
    y = (top + h * 0.93 - sum(heights) - gap * (len(lines) - 1)) / 2
    stroke = max(1, round(font.size * 0.055))
    for i, (line, height) in enumerate(zip(lines, heights)):
        color = "#37E7FF" if i == len(lines) - 1 else "white"
        _center(draw, w / 2, y + height / 2 + stroke * 1.35, line, font, "#1765DF", stroke, "#1765DF")
        _center(draw, w / 2, y + height / 2, line, font, color, stroke, "#02091C")
        y += height + gap


def _speed_type(text, font, width, height):
    """Slant the actual glyphs, fitting their visible ink inside the specified box."""
    font = _fit(text, font, width)
    left, top, right, bottom = font.getbbox(text)
    mask = Image.new("L", (max(1, right - left), max(1, bottom - top)))
    ImageDraw.Draw(mask).text((-left, -top), text, fill=255, font=font)
    scale = min(height / mask.height, width / (mask.width + 0.18 * mask.height))
    size = (max(1, round((mask.width + 0.18 * mask.height) * scale)), max(1, round(mask.height * scale)))
    return mask.transform(size, Image.Transform.AFFINE,
                          (1 / scale, 0.18 / scale, -0.18 * mask.height, 0, 1 / scale, 0),
                          Image.Resampling.BICUBIC)


def _rush_header(image, draw, w, h, caption, rank, count, fallback):
    draw.rectangle((0, 0, w, h - 1), fill="#101013")
    for offset, color in ((-0.034, "#FF512D"), (0, "#FFE52A")):
        draw.polygon([((0.78 + offset) * w, 0), (w, 0), (w, h - 1),
                      ((0.71 + offset) * w, h - 1)], fill=color)
    font = _font("impact.ttf", fallback, h * 0.5)
    lines = _headline(caption.upper(), font, w * 0.62)
    masks = [_speed_type(line, font, w * 0.62, h * (0.36 if len(lines) == 2 else 0.68)) for line in lines]
    gap = h * 0.065
    y = (h - sum(mask.height for mask in masks) - gap * (len(lines) - 1)) / 2
    for mask, color in zip(masks, ("white", "#FFE52A")):
        image.paste(color, (round(w * 0.045), round(y)), mask)
        y += mask.height + gap
    counter = _speed_type(f"#{rank}", font, w * 0.21, h * 0.70)
    image.paste("#101013", (round(w * 0.87 - counter.width / 2), round(h * 0.47 - counter.height / 2)), counter)
    # One notch lights up per clip, even with clip labels switched off.
    step = w * 0.19 / count
    for i in range(count):
        x = w * 0.763 + i * step
        draw.rectangle((x, h * 0.86, x + step * 0.82, h * 0.89),
                       fill="#101013" if i <= count - rank else "#D5B31E")


def _medal(draw, x, y, r, rank, font):
    rim, face, ink = [("#ED8A04", "#FFDC3B", "#713200"), ("#8396B8", "#E1EFFF", "#25345A"),
                      ("#BB582C", "#FFA066", "#631E0F")][rank - 1]
    for side, color in ((-1, "#1670FF"), (1, "#3EDBFF")):
        draw.polygon([(x + side * r * dx, y + r * dy)
                      for dx, dy in ((0, -1.6), (0.95, -1.6), (0.33, -0.33), (-0.4, -0.33))],
                     fill=color, outline="#07132F", width=max(1, round(r * 0.06)))
    for radius, color in ((1.09, "#070D20"), (1, rim), (0.89, "#FFF3CF"), (0.78, face)):
        d = r * radius
        draw.ellipse((x - d, y - d, x + d, y + d), fill=color)
    _center(draw, x, y, str(rank), font, ink)


def _rankings(draw, w, h, header, names, playing, podium, fallback, show_names):
    count = len(names)
    gap = h * 0.39 / max(1, count - 1)
    unit = min(w * 0.08, h * 0.11, gap * 0.72)
    x = w * (0.095 if podium else 0.079)
    stroke = max(1, round(unit * 0.058))
    number_font = _font("ariblk.ttf" if podium else "seguibli.ttf", fallback, unit * 0.86)
    medal_font = _font("ariblk.ttf", fallback, unit * 0.60)
    face = "arialbd.ttf" if podium else "arialbi.ttf"
    active_font = _font(face, fallback, unit * 0.64)
    previous_font = _font(face, fallback, unit * 0.53)
    for rank in range(1, count + 1):
        index = count - rank
        current = index == playing
        y = header + h * 0.10 + gap * (rank - 1)
        if current and podium:
            draw.polygon([(x - unit * 0.92, y - unit * 0.18), (x - unit * 0.92, y + unit * 0.18),
                          (x - unit * 0.64, y)], fill="#38E9FF", outline="#07132F")
        if podium and rank <= 3:
            _medal(draw, x, y, unit * 0.47, rank, medal_font)
        else:
            number = f"{rank}." if podium else f"{rank:02d}"
            font = _fit(number, number_font, unit * 1.32)
            color = "#7BEAFF" if podium else ("#FFE52A" if current else "white")
            _center(draw, x, y, number, font, color, stroke)
        if not show_names or index > playing:
            continue
        name = " ".join(names[index].split())
        if not podium:
            name = name.upper()
        font = active_font if current else previous_font
        length = font.getlength(name)
        if length > 0.57 * w:
            font = font.font_variant(size=max(1, round(unit * 0.45), int(font.size * 0.57 * w / length)))
        if font.getlength(name) > 0.57 * w:
            while name and font.getlength(name + "…") > 0.57 * w:
                name = name[:-1]
            name += "…"
        left = x + unit * 0.95
        width = font.getlength(name)
        if current:
            pad = unit * 0.23
            if podium:
                draw.rounded_rectangle((left - pad, y - unit * 0.46, left + width + pad, y + unit * 0.46),
                                       radius=unit * 0.24, fill="#0B46BC", outline="#68EBFF",
                                       width=max(1, round(unit * 0.04)))
            else:
                draw.polygon([(left - pad * 0.55, y - pad * 2), (left + width + pad * 1.4, y - pad * 2),
                              (left + width + pad * 0.55, y + pad * 2), (left - pad * 1.4, y + pad * 2)],
                             fill="#FFE52A")
            _center(draw, left + width / 2, y, name, font, "white" if podium else "#101013")
        else:
            _center(draw, left + width / 2, y, name, font, (239, 244, 255, 195),
                    max(1, round(stroke * 0.8)), (0, 0, 0, 190))


def _story(draw, w, h, config, names, playing, fallback):
    """A forward-moving chapter header; no leaderboard over the action."""
    background, accent = {
        "classic": ("#15151E", config["theme"]["title_colors"][-1]),
        "rush": ("#17181B", "#FFE52A"),
        "podium": ("#09132F", "#38E9FF"),
    }[config.get("text_style", "classic")]
    draw.rectangle((0, 0, w - 1, h - 1), fill=background)
    pad = w * .045
    step = (w - 2 * pad + .012 * w) / len(names)
    for i in range(len(names)):
        x = pad + i * step
        draw.rounded_rectangle((x, h * .07, x + step - .012 * w, h * .09), radius=h * .01,
                               fill=accent if i <= playing else "#45475C")
    badge = _font("arialbd.ttf", fallback, min(w * .045, h * .14))
    count = f"{playing + 1:02d} / {len(names):02d}"
    badge_width = badge.getlength(count) + badge.size
    draw.rounded_rectangle((pad, h * .16, pad + badge_width, h * .36), radius=h * .06, fill=accent)
    _center(draw, pad + badge_width / 2, h * .26, count, badge, "#0E1020")
    if config["show_clip_names"]:
        label = " ".join(names[playing].split()).upper()
        start = pad + badge_width + w * .03
        font = _fit(label, badge, w - pad - start)
        _center(draw, start + font.getlength(label) / 2, h * .26, label, font, accent)
    title = _font("ariblk.ttf", fallback, h * .26)
    lines = _headline(config["caption"], title, w - 2 * pad)
    title = _fit(max(lines, key=title.getlength), title, w - 2 * pad)
    for i, line in enumerate(lines):
        y = (.675 + .27 * (i - (len(lines) - 1) / 2)) * h
        _center(draw, w / 2, y, line, title, "white")


def draw_overlay(config, header, names, playing):
    # Supersample the vector details and angled type on phone-sized renders.
    width, height = config["width"], config["height"]
    scale = 2 if width <= 1080 else 1
    w, h, header = width * scale, height * scale, header * scale
    image = Image.new("RGBA", (w, h))
    draw = ImageDraw.Draw(image)
    fallback = config["theme"]["font"]
    style = config.get("text_style", "classic")
    if config.get("format") == "story":
        _story(draw, w, header, config, names, playing, fallback)
    elif style == "podium":
        _podium_header(draw, w, header, config["caption"], len(names), fallback)
    elif style == "rush":
        _rush_header(image, draw, w, header, config["caption"], len(names) - playing, len(names), fallback)
    else:
        raise ValueError("Unknown text style.")
    if config.get("format") != "story":
        _rankings(draw, w, h, header, names, playing, style == "podium", fallback, config["show_clip_names"])
    return image.resize((width, height), Image.Resampling.LANCZOS) if scale > 1 else image
