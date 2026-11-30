"""Rebuild PodWin branding offline, with Pillow-only MSIX postprocessing."""

import argparse
import hashlib
import io
import json
import math
from pathlib import Path
import shutil

from PIL import Image, ImageDraw, ImageFont, ImageOps

try:
    import cairosvg
except (ImportError, OSError):
    cairosvg = None

MSIX_MAX_PNG_BYTES = 204_800
MSIX_PALETTE_COLORS = (256, 224, 192, 160, 128, 96, 64, 32, 16, 8)

SCRIPT = Path(__file__).resolve()
STANDALONE = (SCRIPT.parent / "podwin-logo-source.jpg").is_file()
ROOT = SCRIPT.parent if STANDALONE else SCRIPT.parents[1]
BRAND = ROOT if STANDALONE else ROOT / "assets" / "branding"
APP = ROOT / "Windows" if STANDALONE else ROOT / "src" / "PodWin.App" / "Assets"
SCALES = (100, 125, 150, 200, 250, 300, 400)
SIZES = (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256)
TILES = {"Square44x44Logo": (44, 44), "Square150x150Logo": (150, 150),
         "Square71x71Logo": (71, 71), "Square310x310Logo": (310, 310),
         "Wide310x150Logo": (310, 150), "StoreLogo": (50, 50),
         "SplashScreen": (620, 300)}
RECORDS = []
ARTWORK = None


def png_bytes(image):
    output = io.BytesIO()
    image.save(output, "PNG", optimize=True)
    return output.getvalue()


def quantize_with_alpha(image, colors):
    source = image.convert("RGBA")
    quantized = source.quantize(colors=colors, method=Image.Quantize.FASTOCTREE)
    palette = bytearray(quantized.getpalette(rawmode="RGBA"))
    alpha_counts = [[0] * 256 for _ in range(colors)]
    for color, alpha in zip(quantized.tobytes(), source.getchannel("A").tobytes()):
        alpha_counts[color][alpha] += 1
    # Preserve the silhouette; use the source's dominant alpha for antialiased edges.
    for color, counts in enumerate(alpha_counts):
        if counts[0] and counts[255]:
            raise RuntimeError("A palette entry combines transparent and opaque source pixels.")
        if counts[255]:
            palette[color * 4 + 3] = 255
        elif counts[0]:
            palette[color * 4 + 3] = 0
        elif any(counts):
            palette[color * 4 + 3] = max(range(256), key=counts.__getitem__)
    quantized.putpalette(bytes(palette), rawmode="RGBA")
    return quantized


def bounded_msix_png(image):
    data = png_bytes(image)
    if len(data) < MSIX_MAX_PNG_BYTES:
        return data
    for colors in MSIX_PALETTE_COLORS:
        data = png_bytes(quantize_with_alpha(image, colors))
        if len(data) < MSIX_MAX_PNG_BYTES:
            return data
    raise RuntimeError(
        f"MSIX PNG is not smaller than {MSIX_MAX_PNG_BYTES} bytes after palette quantization.")


def save(image, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    data = (bounded_msix_png(image) if path.is_relative_to(BRAND / "msix")
            else png_bytes(image))
    path.write_bytes(data)
    RECORDS.append({"path": str(path.relative_to(ROOT)), "size": list(image.size),
                    "sha256": hashlib.sha256(data).hexdigest()})


def icon(size, compact=False):
    if compact or size <= 48:
        png = cairosvg.svg2png(url=str(BRAND / "podwin-icon-small.svg"),
                              output_width=size * 2, output_height=size * 2)
        return Image.open(io.BytesIO(png)).convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)
    canvas = Image.new("RGBA", (size, size))
    mark = ImageOps.contain(ARTWORK, (round(size * .88), round(size * .88)), Image.Resampling.LANCZOS)
    canvas.alpha_composite(mark, ((size - mark.width) // 2, (size - mark.height) // 2))
    return canvas


def about_icon(size):
    with Image.open(BRAND / "podwin-icon-128.png") as source:
        return source.convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)


def original_icon():
    # A silhouette mask removes the JPEG backdrop without recoloring the artwork.
    path = ("M526 808C526 675 555 605 633 558L1110 329"
            "C1212 278 1360 353 1450 477C1514 568 1528 615 1528 700"
            "V1180C1528 1239 1493 1267 1435 1295L1120 1434"
            "C1076 1454 1027 1440 988 1427L652 1312"
            "C572 1289 526 1242 526 1168Z")
    svg = f'<svg xmlns="http://www.w3.org/2000/svg" width="2048" height="2048"><path d="{path}" fill="white"/></svg>'
    mask = Image.open(io.BytesIO(cairosvg.svg2png(bytestring=svg.encode()))).getchannel("A")
    with Image.open(BRAND / "podwin-logo-source.jpg") as source:
        if source.size != (2048, 2048):
            raise ValueError("The silhouette mask requires the original 2048 x 2048 source.")
        artwork = source.convert("RGBA")
    artwork.putalpha(mask)
    return artwork.crop(mask.getbbox())


def tile(width, height):
    canvas = Image.new("RGBA", (width, height))
    mark = icon(min(width, height))
    canvas.alpha_composite(mark, ((width - mark.width) // 2, (height - mark.height) // 2))
    return canvas


def lockup(font_path, light=False):
    canvas = Image.new("RGBA", (1600, 480))
    canvas.alpha_composite(icon(480), (125, 0))
    font = ImageFont.truetype(str(font_path), 230)
    draw = ImageDraw.Draw(canvas)
    draw.text((610, 225), "Pod", font=font, anchor="lm", fill="#152a4d" if light else "#f1f6fc")
    x = 610 + round(draw.textlength("Pod", font=font))
    draw.text((x, 225), "Win", font=font, anchor="lm", fill="#0077ba" if light else "#23cbe1")
    return canvas


def generate(font_path):
    global ARTWORK
    if cairosvg is None:
        raise RuntimeError(
            "CairoSVG is required for a full rebuild; use --postprocess-msix for existing assets.")
    RECORDS.clear()
    ARTWORK = original_icon()
    APP.mkdir(parents=True, exist_ok=True)
    for size in (64, 128, 256, 512, 1024, 2048):
        save(icon(size), BRAND / f"podwin-icon-{size}.png")
    with Image.open(BRAND / "podwin-logo-source.jpg") as original:
        save(original.convert("RGB"), BRAND / "podwin-logo.png")
    save(ARTWORK, BRAND / "podwin-icon-cutout.png")
    for size in (512, 2048):
        png = cairosvg.svg2png(url=str(BRAND / "podwin-icon.svg"), output_width=size, output_height=size)
        save(Image.open(io.BytesIO(png)).convert("RGBA"), BRAND / f"podwin-vector-{size}.png")
    for light in (False, True):
        save(lockup(font_path, light), BRAND / f"podwin-horizontal-{'light' if light else 'dark'}.png")
    banner = Image.new("RGBA", (1280, 640), "#101c30")
    banner.alpha_composite(lockup(font_path).resize((1200, 360), Image.Resampling.LANCZOS), (40, 100))
    ImageDraw.Draw(banner).text((640, 500), "Native Windows 11 container management",
                               font=ImageFont.truetype(str(font_path), 32), anchor="mm", fill="#b9d5ea")
    save(banner, BRAND / "podwin-banner.png")
    save(icon(180), BRAND / "apple-touch-icon.png")
    for size in (192, 512):
        save(icon(size), BRAND / f"android-chrome-{size}.png")
    save(icon(32), BRAND / "favicon-32.png")
    frames = [icon(size) for size in SIZES]
    # Velopack 1.2.161 silently drops Pillow's BMP frames; PNG frames embed correctly.
    frames[-1].save(APP / "PodWin.ico", sizes=[(n, n) for n in SIZES],
                    append_images=frames[:-1], bitmap_format="png")
    shutil.copyfile(APP / "PodWin.ico", BRAND / "podwin.ico")
    shutil.copyfile(APP / "PodWin.ico", BRAND / "favicon.ico")
    for scale in SCALES:
        save(about_icon(math.ceil(32 * scale / 100)), APP / f"AboutIcon.scale-{scale}.png")
        save(icon(math.ceil(16 * scale / 100), compact=True), APP / f"TitleBarIcon.scale-{scale}.png")
        for name, (width, height) in TILES.items():
            save(tile(math.ceil(width * scale / 100), math.ceil(height * scale / 100)),
                 BRAND / "msix" / f"{name}.scale-{scale}.png")
    for size in SIZES:
        for suffix in ("", "_altform-unplated", "_altform-lightunplated"):
            save(icon(size), BRAND / "msix" / f"Square44x44Logo.targetsize-{size}{suffix}.png")
    with Image.open(APP / "PodWin.ico") as ico:
        if ico.ico.sizes() != {(n, n) for n in SIZES}:
            raise RuntimeError("ICO frame sizes do not match the Windows size catalog.")
    for record in RECORDS:
        with Image.open(ROOT / record["path"]) as image:
            if list(image.size) != record["size"]:
                raise RuntimeError(f"Image dimensions changed: {record['path']}")
    manifest = {"sourceSha256": hashlib.sha256((BRAND / "podwin-logo-source.jpg").read_bytes()).hexdigest(),
                "renderer": {"Pillow": Image.__version__, "CairoSVG": cairosvg.__version__},
                "icoSizes": list(SIZES), "scales": list(SCALES), "images": RECORDS}
    (BRAND / "asset-catalog.json").write_text(json.dumps(manifest, separators=(",", ":")) + "\n", encoding="utf-8")


def generate_about_icons():
    RECORDS.clear()
    APP.mkdir(parents=True, exist_ok=True)
    for scale in SCALES:
        save(about_icon(math.ceil(32 * scale / 100)), APP / f"AboutIcon.scale-{scale}.png")
    catalog_path = BRAND / "asset-catalog.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8"))
    prefix = str((APP / "AboutIcon.png").relative_to(ROOT)).removesuffix("AboutIcon.png")
    catalog["images"] = [
        record for record in catalog["images"]
        if not record["path"].startswith(prefix + "AboutIcon.scale-")
    ] + RECORDS
    catalog_path.write_text(json.dumps(catalog, separators=(",", ":")) + "\n", encoding="utf-8")
    return len(RECORDS)


def postprocess_msix_assets():
    catalog_path = BRAND / "asset-catalog.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8"))
    records = {record["path"]: record for record in catalog["images"]}
    changed = 0
    for path in sorted((BRAND / "msix").glob("*.png")):
        record_path = str(path.relative_to(ROOT))
        record = records.get(record_path)
        if record is None:
            raise RuntimeError(f"asset-catalog.json is missing {record_path}.")
        if path.stat().st_size >= MSIX_MAX_PNG_BYTES:
            with Image.open(path) as image:
                data = bounded_msix_png(image.convert("RGBA"))
            path.write_bytes(data)
            changed += 1
        else:
            data = path.read_bytes()
        with Image.open(path) as image:
            record["size"] = list(image.size)
        record["sha256"] = hashlib.sha256(data).hexdigest()
    oversized = [
        path.name for path in (BRAND / "msix").glob("*.png")
        if path.stat().st_size >= MSIX_MAX_PNG_BYTES
    ]
    if oversized:
        raise RuntimeError(
            f"MSIX PNG size limit exceeded after postprocessing: {', '.join(oversized)}")
    catalog_path.write_text(json.dumps(catalog, separators=(",", ":")) + "\n", encoding="utf-8")
    return changed


def export(destination):
    if destination.resolve().is_relative_to(ROOT):
        raise ValueError("The export folder must be outside the source checkout.")
    shutil.copytree(BRAND, destination, dirs_exist_ok=True)
    shutil.copytree(APP, destination / "Windows", dirs_exist_ok=True)
    shutil.copyfile(Path(__file__), destination / Path(__file__).name)
    catalog = json.loads((BRAND / "asset-catalog.json").read_text(encoding="utf-8"))
    for record in catalog["images"]:
        path = ROOT / record["path"]
        record["path"] = str(path.relative_to(BRAND) if path.is_relative_to(BRAND)
                             else Path("Windows") / path.relative_to(APP))
    (destination / "asset-catalog.json").write_text(json.dumps(catalog, separators=(",", ":")) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--font", type=Path, default=Path(r"C:\Windows\Fonts\seguisb.ttf"))
    parser.add_argument("--export-dir", type=Path)
    parser.add_argument(
        "--postprocess-msix",
        action="store_true",
        help="Bound existing MSIX PNGs with Pillow without requiring CairoSVG.")
    parser.add_argument(
        "--about-icons-only",
        action="store_true",
        help="Generate About icons from the existing 128 px artwork without CairoSVG.")
    args = parser.parse_args()
    if args.about_icons_only:
        count = generate_about_icons()
        print(f"Generated {count} About icons and updated asset-catalog.json.")
        raise SystemExit
    if args.postprocess_msix:
        changed = postprocess_msix_assets()
        if args.export_dir:
            export(args.export_dir)
        print(f"Postprocessed {changed} MSIX PNGs and updated asset-catalog.json.")
        raise SystemExit
    if not args.font.is_file():
        parser.error("Provide an installed Segoe UI Semibold font using --font.")
    generate(args.font)
    if args.export_dir:
        export(args.export_dir)
    print(f"Generated {len(RECORDS)} PNGs, multi-size ICOs, and asset-catalog.json.")
