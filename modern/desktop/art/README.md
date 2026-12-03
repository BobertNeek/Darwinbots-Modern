# Microscope plate

The viewport composites each organism's **saved color** beneath a shared optical-relief
tile. Three stable lineage silhouettes and a photosynthetic spindle distinguish
organisms without guessing behavior from their appearance. A faceted shell marks a
normal virus packet when magnified; the actual packet, position and impact colors
come from the engine. These shapes are fictional visualizations.

To rebuild the included contours and transparent atlas, use Python with NumPy,
SciPy and Pillow: `python modern/desktop/art/microscopy.py --proof /tmp/plate.png`.
The shipped application does not use Python or generate textures at runtime.

For a reproducible classic/remaster pair from the real Avalonia/Skia world view, set
`DARWINBOTS_GUI_AUDIT_DIR` to an output directory and run
`dotnet test modern/desktop/tests/Darwinbots.Desktop.Tests --filter FullyQualifiedName~MicroscopyRenderedTests`.
Both frames use the same snapshot and camera. The classic reference disables skins.
