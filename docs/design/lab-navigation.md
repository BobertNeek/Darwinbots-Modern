# Laboratory navigation

The launch screen is the preparation bench; the running world is the experiment. Both use dark spruce for the lab identity, warm paper for controls and a single selection mark. Scenario illustrations distinguish living, blank and mixed starting cultures without relying on colour. They are illustrative, not organism-state indicators. The existing file menus, modes, defaults and shortcuts remain authoritative.

| Surface | Hierarchy | Narrow layout / input |
| --- | --- | --- |
| World setup | Lab identity → culture workbench → three illustrated, labelled starting cultures → existing advanced settings and launch | Cards wrap their captions, are named radio buttons and show focus independently of the selected seal. |
| Running world | Small lab mark → original menu groups → command finder | The caption collapses before the icon; no top-level menu is demoted at the supported 720-pixel minimum. |
| Command index | Search → ranked matches with menu path and shortcut → run/cancel | Open with Ctrl+Shift+P. Type any combination of name, shortcut or path; Up/Down keeps focus in search, Enter runs the selection, Escape cancels. Disabled commands explain why, and hidden branches are not indexed. |

The index dispatches the same command ID as the native menu; it does not register the indexed shortcuts again. In particular, Ctrl+K is still the historic robot command, not a new search shortcut.

**Rendered checks:** filter the desktop test project to `LabCommandFinderTests` and `LegacyMenuBarTests`. Set `DARWINBOTS_MENU_EVIDENCE` to an output directory for PNG receipts of the launch and command screens. The launch check changes the selected culture by keyboard and verifies the mode passed to world creation. The command check uses an actual menu, owner, modal, disabled selection and dispatch.
