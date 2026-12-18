# Darwinbots Modern documentation

Start with the [product guide](../README.md). Use the [verification ledger](../modern/docs/verification.md) for current acceptance, tested revisions, hardware and remaining gaps.

## What do you need to check?

| Task | Evidence or instructions |
| --- | --- |
| Finish a Windows walkthrough | [Offline acceptance steps and required observations](../modern/docs/windows-offline-acceptance.md) |
| Check original behavior | [DB2 defaults and sysvars](verification/db2-defaults-and-sysvars-audit.md) · [Menu crosswalk](../modern/docs/offline-main-menu-crosswalk.csv) · [Gene activation meter](../modern/docs/gene-activation-meter.md) |
| Compare the interface | [Designs](../modern/docs/interface/designs/) · [Desktop captures](../modern/docs/interface/captures/) · [Rendered control audit](parity/gui-parity-report.md) |
| Check CPU measurements | [Live controls and throughput](../modern/docs/performance/desktop/2026-10-25-live-controls-cpu-throughput.md) · [UTF-8 parser allocation reduction](../modern/docs/performance/desktop/2026-10-25-utf8-parser-allocation-reduction.md) |
| Interpret GPU measurements | [Lavapipe software Vulkan benchmark](../modern/docs/performance/gpu/lavapipe-software-vulkan-throughput.md) · [RTX 3050 Vulkan checks, 8 passed](parity/evidence/portable-and-physical-gpu-receipt.json) |

Each performance report links to its raw samples. The parser test measures allocation per parse. Lavapipe runs on the CPU.

## Historical evidence

Each report covers its own revision and fixtures. Check the ledger before using an older conclusion.

| Checkpoint | Evidence |
| --- | --- |
| October 21, 2026 | [Offline walkthrough and limits](parity/db24832-completion-report-2026-10-21.html) · [Native UI pass 65 observations](../output/native-ui65-20261021/completion.json) |
| October 14, 2026 | [Parity audit](parity/db24832-parity-report-2026-10-14.html) · [Qualification batches](parity/evidence/batch-2026-10-14/) |
| October 11, 2026 | [Audit](parity/db24832-fresh-audit-2026-10-11.html) · [Test summaries](parity/evidence/test-summaries/) · [Test logs](parity/evidence/test-logs/) · [File exchange captures](parity/evidence/file-exchange-captures/) · [Vision captures](parity/evidence/vision/) |
| Design decisions | [Interface](design-history/interface/) · [Simulation](design-history/simulation/) · [Parity](design-history/parity/) |

## Rendered verification

Compare the [control matrix](parity/control-surface-matrix.md) with its [machine-readable rows](parity/control-surface-matrix.json). Run the desktop audit from the repository root.

```powershell
pwsh docs/verification/control-surface-audit/run-rendered-audit.ps1
```

The command runs the Avalonia desktop tests, validates the matrix and writes ignored screenshots under `docs/verification/control-surface-audit/modern/`. CI publishes equivalent workflow artifacts.

## Behavioral authority

Use the VB6 source in `Darwinbots2/` for legacy formulas, sysvars, phase ordering and control intent. DarwinbotsC is a secondary reference. Identify the executable version and cases tested for each black-box comparison.
