# dmgbuild settings for the drag-to-Applications window. The art comes from
# tools/dmg/make-background.swift, which draws for exactly this layout.
#   dmgbuild -s scripts/dmg-settings.py -D app=build/Pinch.app "Pinch" build/Pinch-0.1.0.dmg
import os.path

app = defines["app"]  # noqa: F821 (dmgbuild provides `defines`)
background = defines.get("background", "Resources/DMG/background.tiff")  # noqa: F821
icon = defines.get("icon", "Resources/AppIcon.icns")  # noqa: F821

format = "UDZO"
filesystem = "HFS+"
files = [app]
symlinks = {"Applications": "/Applications"}

window_rect = ((200, 140), (640, 400))
default_view = "icon-view"
show_status_bar = False
show_tab_view = False
show_toolbar = False
show_pathbar = False
show_sidebar = False
icon_size = 128
text_size = 13
icon_locations = {
    os.path.basename(app): (170, 190),
    "Applications": (470, 190),
}
