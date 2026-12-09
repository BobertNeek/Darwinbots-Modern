# Darwinbots Modern — PC Game Settings Specification

This document tracks the applicable PC game settings implemented in **Darwinbots Modern** (`GameSettingsConfig`, `GlobalSettingsWindow`, `BioLabAudioEngine`, `WorldViewport`, and `MainWindow`).

## Implemented Categories
1. **Display & Graphics** — Display Mode (Borderless Windowed / Windowed / Fullscreen) with 15-second Keep Changes confirmation & auto-revert, Display Monitor selector, Resolution selector, Gameplay & Background FPS Limits, Graphics Preset (Low / Medium / High / Ultra / Custom), Organic Microscopy & Effects toggles, Brightness/Contrast, Vignette, plus Legacy Display & Startup compatibility controls.
2. **Audio** — Independent Master, Music (Moody Classical Score + Movement picker), Pond SFX, Ambient Atmosphere, and UI Sounds buses (0–100% + Mute toggles), Dynamic Range (Standard / Concert Hall / Night Mode), Mono Audio, Mute When Unfocused, and live SFX preview buttons.
3. **Controls (Keyboard & Mouse)** — Pan Sensitivity, Zoom Scroll Sensitivity, Invert Zoom Scroll, Invert Pan Drag, and categorized Keybindings table with **Primary** and **Secondary** bind slots, `Esc` cancel, `Del`/`Backspace` clear, and duplicate conflict detection & swap.
4. **Interface (HUD)** — HUD Preset (Full Bio-Lab / Minimal / Classic Lab), HUD Opacity, UI Scale, individual HUD drawer/pill toggles, Performance Overlay (Off / FPS+TPS / Detailed Frame Profiler) + Overlay Position, and Auto-Save Frequency.
5. **Accessibility** — Colorblind Mode (Off / Deuteranopia / Protanopia / Tritanopia), High Contrast Mode, Font Size (Normal / Large / Extra Large), Reduced Motion / Photosensitivity toggles (Disable Impact Flashes, Cell Pulse, Fluid Shimmer), and Mono Audio (synced with Audio).
6. **Simulation Tabs** — Advanced Mutation, League, and Evolution rules preserved alongside the PC game settings.

## System Behaviors
- **Plain-Text Versioned Config:** Saved as indented JSON (`schemaVersion: 1`) at `%LOCALAPPDATA%\Darwinbots Modern\game-settings.json`, with safe fallback to defaults on corruption or missing hardware.
- **Dirty State Guard:** Prompts **Save & Apply / Discard / Cancel** when leaving with unsaved changes.
- **15-Second Display Revert Timer:** Automatically reverts Display Mode / Monitor / Resolution if unconfirmed.
- **Reset Controls:** Both **Reset Tab** and **Reset All Settings** with confirmation modal.
- **Dynamic Descriptions Panel:** Right-hand pane explains the hovered/focused setting and its live/apply/performance impact.
- **Keyboard Navigation:** `Q` / `E` cycles settings tabs; full keyboard and mouse navigation across all controls.
