# Darwinbots Modern

Build a cell, release it into a living pond and see which of its descendants survive. Every swimmer gets its behaviour from editable DNA. A change to a single gene can alter how a family hunts, turns or divides.

## Play

Open **Darwinbots.Desktop.exe** from the Windows build and choose **Dive in**. You can play offline. The game opens straight into a mixed pond of sun leaves, reef grazers and amber roamers.

- **First Bloom** walks you through inspecting a swimmer, feeding it, mutating a cluster and building a nursery. Put a warm vent in open water, then release a Sunburst founder. Watch for the gold diamonds. Once the family reaches four, grow it to eight or keep it alive for 120 more cycles.
- **Inspect** a cell to follow it, jump to a living offspring, see its nine eyes or edit its DNA. **Clone with edits** lets you race a variation against its parent. A gene card is a PNG that carries the actual DNA.
- **Habitat** paints currents, mud, light, warm vents or toxins. Choose **Portal** and click once for the entrance and again for the exit. **Barrier** blocks a route. Use **Undo** to remove your last placement.
- **Build** combines a starting behaviour with optional genes. Change the energy split, try turning before division or add tails. The DNA editor and visual gene rack feed the same simulation.
- **Lab** holds the Bestiary, gene splicer, family history, graphs and league. Select a swimmer before entering the arena to test it against a champion. League matches use copies. Watch population and reserves swing during each round and release the winner into your pond. The field guide is always available here.
- **Missions** start with three tutorials, then introduce an outbreak, colony teamwork and the two routes through the Divided Fen. Revise your draft after a loss. Winning founders appear in the Bestiary. When you enter from a live pond, use **Menu → Return to pond** to resume that pond. Its return point lasts for the current session.
- **Custom pond** changes the roster, rules and environment before launch. **Settings** handles the display, audio, controls, interface and accessibility.

Drag open water to pan. Scroll to zoom. Double-click a swimmer to follow it. Use **Fit** to find the whole pond again.

### Default controls

| Key | Action |
| --- | --- |
| Space | Play or pause |
| S | Step one cycle |
| 1 to 6 | Inspect, feed, mutate, place a barrier, shape a habitat or build a cell |
| F | Follow the selected cell or release the camera |
| A | Toggle automatic camera |
| 0 | Fit the pond |
| H | Hide or show the controls |
| F1 | Open First Bloom, even after earning the badge |
| Esc | Put away a tool, close the lab or open the pause menu |

Change these bindings in **Settings**.

### Reading the Fen station

The moving dot tracks your daughter. North is shorter. South lets you draw extra energy from the source colony at the station. Use **Trim bearing** if she stops making progress toward the east bank.

After you open the marsh, the gold label shows which bank has the lamp. The small bar below each pair of vials shows the charge available for the next draw. Draw when it fills. A full vial means one sample has shipped. Give both banks time in the light, and restore pigment before it runs out.

Treatments and draws can only spend a cell’s energy above 240. Finish with two samples from each bank, at least three western cells and an eastern pair. If the east is down to one cell when the last sample ships, give it enough light to divide again.

## Simulation speed

The speed button cycles through 1×, 5×, 20× and Max. Mission time at 1× advances five cycles per second. Pause and **Step** to see one decision at a time.

**GPU Turbo** runs the sandbox at Max. You can switch it on or off while following a swimmer. The camera stays with that cell as long as it lives. Pause and use **Step** for a closer look.

Check the cycles per second (TPS) beside the population count. Small ponds can run faster on CPU. GPU Turbo runs cells in parallel, so outcomes can differ. Scored missions use the CPU rules.

Turbo supports up to 64 living species, 16 barriers, 16 habitat zones and 16 teleporters. If a pond exceeds those limits, it stays on CPU.

## Compatibility

The native engine accepts plain-text Darwinbots DNA and reads the original bot collection in `Installer/bots`. The editor shares its system variable table with the engine. The desktop game uses one pond interface. Native file tools and test fixtures remain available to developers.

For historical file formats and measured limits, see the [compatibility ledger](modern/docs/verification.md#compatibility-and-observation-limits).

## Run from source

Build requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Rust 1.96 or newer
- A `wgpu` compute driver for GPU Turbo. The desktop game starts on CPU.

Run this command in the repository root.

```powershell
dotnet run -c Release --project modern/desktop/src/Darwinbots.Desktop/Darwinbots.Desktop.csproj
```

The desktop project builds and copies the native Rust engine automatically.

Cross-platform packages are produced by the [Modern cross-platform workflow](https://github.com/BobertNeek/Darwinbots-Modern/actions/workflows/modern-cross-platform.yml). The verification ledger records the qualified Windows package and its hashes.

For command-line simulation options, run the following.

```powershell
cargo run -p darwinbots-cli -- --help
```

## Build and verification

```powershell
cargo test --workspace
dotnet test modern/desktop/tests/Darwinbots.Desktop.Core.Tests/Darwinbots.Desktop.Core.Tests.csproj
dotnet test modern/desktop/tests/Darwinbots.Desktop.Tests/Darwinbots.Desktop.Tests.csproj -c Release --filter "FullyQualifiedName~PondPlayRenderedTests|FullyQualifiedName~PondEcologyTests|FullyQualifiedName~LeagueMatchTests"
pwsh docs/verification/control-surface-audit/run-rendered-audit.ps1
```

To publish a standalone Windows build, run the following.

```powershell
dotnet publish modern/desktop/src/Darwinbots.Desktop/Darwinbots.Desktop.csproj `
  -c Release -r win-x64 --self-contained true -o modern/dist/win-x64
```

See the [verification ledger](modern/docs/verification.md) for measured results, exact commit qualifications, remaining observation limits and performance receipts. Run relevant checks serially; hosted CI does not replace physical GPU or native desktop evidence.

## Repository map

| Path | Purpose |
| --- | --- |
| `modern/engine/` | Headless Rust engine, C ABI, CPU backend, and `wgpu` acceleration |
| `modern/cli/` | Headless command-line runner |
| `modern/desktop/` | .NET 10/Avalonia desktop application and tests |
| `Installer/bots/` | Bundled legacy DNA corpus and starter species |
| `Darwinbots2/` | Authoritative VB6 reference implementation |
| `DarwinbotsC/` | Secondary C++ reference implementation |
| `docs/` | Current verification, parity evidence, and historical design records |

Start with the [documentation index](docs/README.md). The historical Darwinbots Wiki remains available at [wiki.darwinbots.com](http://wiki.darwinbots.com/w/Main_Page).

## License

Darwinbots Modern is distributed under the legacy DarwinBots terms in [LICENSE.md](LICENSE.md). Those terms require attribution and restrict redistribution to non-commercial, nonprofit distributions unless the author agrees otherwise.
