# Optical objectives

**Composition.** Native lineage pigment first; an ivory grazing edge and a deeper shadow describe a translucent body. Use charcoal water or the player's arena colour, keep an etched crosshair only at reticle intersections, and draw only ties that exist in the snapshot. No floating “dust” that might be mistaken for a shot.

| View | Silhouette and material |
| --- | --- |
| Overview | Below six logical pixels of radius, preserve the native dot. A softened, prefiltered overview tile introduces lineage-stable silhouettes without subpixel sparkle. |
| Colony | Rounded rods, bent vibrios, clustered cocci, photosynthetic pods, occasional spirals and chains. Soft relief and native pigment keep those silhouettes distinct. Native colours and headings identify individuals. An actual tie reads as a fine sleeved strand. |
| Inspection | Zoom scales the specimen beyond the former 28-pixel cap (up to 120 px radius). A translucent grazing edge, layered cuticle and opaque diffuse core reveal matte inclusions and real differences in interior pattern. The plant has shallow lamellae distinct from the mobile forms. The six-spoked crystalline virus has a different material, but its saved endpoint stays intact. |

The presenter composites a neutral, pre-baked five-tile atlas over each eligible native body, with no per-cell procedural shading or pass over neighbouring organisms. The same single draw uses independently prefiltered 24/72/256-pixel tiles selected by physical screen diameter. Classic/old-colour and transparent instances keep the old body, sizing and centre pick. Reticle geometry is cached per viewport size. The macro picker resolves the rotated contour, not its rectangular tile.

**Author and inspect.** From the repo root, run `python modern/desktop/art/microscopy.py --proof /tmp/optical-material.png` to generate the contours, atlas and a material proof. To see actual frames, run `DARWINBOTS_GUI_AUDIT_DIR=/tmp/colony dotnet test modern/desktop/tests/Darwinbots.Desktop.Tests --filter FullyQualifiedName~MicroscopeObjectiveTests`. It renders the same fixed snapshot through the real viewport at 1×, 2.07× and 6.19×; it does not enlarge screenshots. The test also checks actual visible pigment, picking on the magnified silhouette and missing its transparent corner. Fixtures here are controlled gameplay-snapshot rows, not captures of a live simulation evolving in real time.

### Surface contacts

The simulator reports an impact at the shot's previous position; the regular particle endpoint may be somewhere else. Because native flashes are painted behind bodies, a hit inside an opaque cell can otherwise produce exactly the same picture as no hit. In the microscope view only, a two-tone ripple repeats the actual typed colour over the cell on the flash frame. Measured velocity gives a moving flash a curved bow; a zero-velocity contact gets a circular ripple instead. Quiet packets, disabled impact display and the next tick get no new cue. A 96-glint decorative budget bounds busy fields without dropping any underlying native event. Run `MicroscopeContactTests` with the audit directory set for active/suppressed/following-tick real viewport evidence.
