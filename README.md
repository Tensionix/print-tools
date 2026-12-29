# Audion Print Tools 1.0.0

<!-- audion:release -->
<p align="center">
  <a href="https://audion.dev/downloads/print-tools"><img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0b6db8?style=flat-square&logo=windows&logoColor=white"></a>
  <a href="https://github.com/Tensionix/print-tools/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/Tensionix/print-tools?style=flat-square&label=release&color=2a7488"></a>
  <a href="https://github.com/Tensionix/print-tools/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Tensionix/print-tools/total?style=flat-square&label=downloads&color=5fd08a"></a>
  <a href="https://github.com/Tensionix/print-tools/blob/main/LICENSE"><img alt="License" src="https://img.shields.io/github/license/Tensionix/print-tools?style=flat-square&color=5fd08a&cacheSeconds=3600"></a>
</p>

**Version 1.2.0** · 2026-12-29 · 21.1 MB

- [Direct download](https://dl.audion.dev/print-tools/1.2.0/Audion_Print_Tools_v1.2.0_Full.zip) — unmetered, no rate limits
- [Project page](https://audion.dev/downloads/print-tools) — every version and how to install
- [GitHub release](https://github.com/Tensionix/print-tools/releases/tag/v1.2.0)

<p align="center"><img src="docs/screenshot.png" alt="The program window" width="560"></p>

`SHA-256: f1734dc761a038ab53faefe152888af562717f2ed93087a4db90391e2f57ebeb`

---

An **Audion** tool, published by [Tensionix](https://github.com/Tensionix).
<!-- /audion:release -->


[English README](docs/README_EN.md) · [User Guide](docs/USER_GUIDE_EN.md) | [Русский README](docs/README_RU.md) · [Руководство](docs/USER_GUIDE_RU.md)

Preview both sides of a print job, plan MapInfo strips across plotter rolls and check paper use before sending a job.

Open Start.exe on Windows x64 with the .NET 10 runtime installed. Run print_cli.cmd self-test in the application folder for an offline check. The download includes SKILL.md for agent-assisted setup.

[CLI reference in Russian](docs/CLI.md)

## Choose a workflow

| Source | Where to start | Result |
|---|---|---|
| PDF or image | Pick one Windows printer and PDF or Images | Preview physical sides and send the job |
| Several designs for a plotter | Select one plotter and «Раскладка на рулоне» | Pack complete pages on a roll at their original size |
| MapInfo WOR | Assign plotters and choose MapInfo | Plan strips, seams, rotation and paper use |
| Slides | Select Microsoft Print to PDF and PowerPoint | Save one PDF per presentation |
| Word or Excel | Export to PDF from the source application | Check the page breaks and print in PDF mode |

## Before the first run

1. Open «Устройства» and check the printer model and address. Identical printers may have different trays and roll balances. Prefer an existing connection if several queues lead to the same device.
2. In «Печать», add your files and select the ones to print. The copy count applies to every selected file. Start with one copy.
3. Keep 100% for scale drawings. Use fit to page when the exact scale is optional. Verify the final dimensions in millimetres.
4. Open «Проверить и посмотреть». Compare pages, sides and sheets. Two duplex pages can share a single sheet. Check where the next copy begins.
5. Confirm the job after checking the preview. For expensive media, start with a [small proof](docs/PROOFS_RU.md).

## Troubleshooting

- **Only Save draft is available.** Check the selected printer and format. The app can save drafts for Office, CorelDRAW and discs. Export to PDF in the source application for paper output.
- **The job needs a different roll.** The top badges show loaded media. Planner checkboxes control the widths you allow. Pick the actual roll slot in the job settings.
- **A job disappeared.** Check the Windows, server and device queues and inspect the output before retrying.
- **One side is damaged.** Find the original path in «Статистика → Мои отправки». Prepare a replacement side or strip. Check orientation and copy count before sending.
