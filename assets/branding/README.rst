PodWin branding
===============

The owner supplied podwin-logo-source.jpg. It is preserved byte-for-byte;
podwin-logo.png is its lossless-format conversion, not a higher-detail source.
The supplied raster has an opaque, textured background. Do not treat it as a
transparent app icon.

podwin-icon.svg is a hand-built vector adaptation of the supplied capsule,
ribbing, four container units and blue/teal palette, not the original design
source or an automatic trace. podwin-icon-small.svg deliberately omits fine
detail for 16-48 px icons. Neither SVG embeds a raster image or requires a font.
The vector adaptation is visually distinct from the original illustration.
Owner approval of that adaptation remains a design gate.

Regenerate from the repository root with Python 3, Pillow 12.3.0 and
CairoSVG 2.9.0 (and its Cairo runtime), plus an installed Segoe UI Semibold font::

    python tools\Generate-Branding.py
    python tools\Generate-Branding.py --postprocess-msix
    python tools\Generate-Branding.py --export-dir "C:\path\to\logo-folder"

The generator is offline and does not install dependencies. Use --font to
specify the installed font path; the font itself is not redistributed.
MSIX PNGs must be smaller than 204,800 bytes by adaptive RGBA palette quantization
only when optimized output exceeds the limit. The Pillow-only postprocess mode
reapplies that bound to existing MSIX assets without requiring CairoSVG.
Export copies this directory plus the app's Assets into a Windows subfolder.
The exported Generate-Branding.py can also run directly in that folder.
asset-catalog.json records PNG dimensions/hashes, source hash, renderer versions,
ICO sizes and scale factors. ICOs contain independent size-tuned frames.
Frames are PNG-encoded for Windows 11 and Velopack 1.2.161 compatibility;
that Velopack version silently produces empty icon groups from Pillow BMP ICOs.
App/Store exports use the supplied illustration above 48 px and the simplified
vector at smaller sizes; title bar exports use the simplified vector at all DPIs.

Asset map
---------

* podwin-logo.png: original 2048 px square artwork for marketing.
* podwin-icon.svg and podwin-icon-small.svg: vector adaptation masters.
* podwin-icon-cutout.png: original artwork with a hand-defined silhouette mask.
* podwin-icon-64.png through podwin-icon-2048.png: transparent original-art
  exports, with safe margins. 2048 px is an upscale, not additional source detail.
* podwin-vector-512.png / -2048.png: previews of the separate vector adaptation.
* podwin-horizontal-dark.png / -light.png: transparent 1600 x 480 lockups;
  the suffix names the intended background, not the text color.
* podwin-banner.png: opaque 1280 x 640 GitHub/web banner.
* favicon.ico, favicon-32.png, apple-touch-icon.png and ``android-chrome-*.png``:
  website assets. No website code or deployment is included in this repository.
* src\PodWin.App\Assets\PodWin.ico: executable, taskbar/window and Velopack icon.
* ``src\PodWin.App\Assets\TitleBarIcon.scale-*.png``: size-tuned WinUI title bar.
* msix: package artwork linked into the unsigned Store build's Assets directory;
  it is not copied into the default Direct output.

MSIX files cover 100/125/150/200/250/300/400 percent, with dimensions rounded
up, for Square44x44Logo, Square150x150Logo, Square71x71Logo, Square310x310Logo,
Wide310x150Logo, StoreLogo and SplashScreen. Target-size Square44x44Logo files
cover 16/20/24/30/32/36/40/48/60/64/72/80/96/128/256 px in default, unplated
and lightunplated forms. The transparent color mark works on either background;
theme variants intentionally use identical artwork. Package.appxmanifest uses
the StoreLogo, Square44x44Logo and Square150x150Logo base names with
BackgroundColor="transparent"; the remaining tile/splash exports are staged.
No reserved publisher identity
or Store certification is implied. Badge artwork is not required for this app.

References: https://learn.microsoft.com/windows/apps/design/iconography/app-icon-construction
and https://learn.microsoft.com/windows/apps/design/iconography/app-icons.
No Docker, Podman or WSLc Desktop Manager assets are included. The pane motif
reflects the supplied design; it does not imply Microsoft endorsement or confer
rights to Microsoft trademarks. No separate brand-asset license is granted here.
