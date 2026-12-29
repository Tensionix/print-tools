# First job in Audion Print Tools 1.2.0

<!-- audion:release -->
<p align="center">
  <a href="https://audion.dev/downloads/print-tools"><img alt="Windows" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0b6db8?style=flat-square&logo=windows&logoColor=white"></a>
  <a href="https://github.com/Tensionix/print-tools/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/Tensionix/print-tools?style=flat-square&label=release&color=2a7488"></a>
  <a href="https://github.com/Tensionix/print-tools/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Tensionix/print-tools/total?style=flat-square&label=downloads&color=5fd08a"></a>
  <a href="https://github.com/Tensionix/print-tools/blob/main/LICENSE"><img alt="License" src="https://img.shields.io/github/license/Tensionix/print-tools?style=flat-square&color=5fd08a&cacheSeconds=3600"></a>
</p>

**Version 1.2.0** · 2026-12-29 · 21.1 MB

- [Direct download](https://audion.dev/get/print-tools/1.2.0/Audion_Print_Tools_v1.2.0_Full.zip) — unmetered, no rate limits
- [Project page](https://audion.dev/downloads/print-tools) — every version and how to install

<p align="center"><img src="docs/screenshot.png" alt="The program window" width="560"></p>

`SHA-256: f1734dc761a038ab53faefe152888af562717f2ed93087a4db90391e2f57ebeb`

---

An **Audion** tool, published by [Tensionix](https://github.com/Tensionix).
<!-- /audion:release -->


[English README](docs/README_EN.md) · [User Guide](docs/USER_GUIDE_EN.md) | [Русский README](docs/README_RU.md) · [Руководство](docs/USER_GUIDE_RU.md)

[Proofs in Russian](docs/PROOFS_RU.md) · [Release tests in Russian](docs/RELEASE_1_2.md)

Extract the Full ZIP on Windows x64, keep App beside Start.exe and install the .NET 10 x64 runtime. Run Start.exe. Office conversion requires the corresponding desktop applications. Direct WOR output requires MapInfo.

## Choose a workflow

| Input | Where to start | Result |
| --- | --- | --- |
| PDF or images | Select one printer and PDF or Images | Inspect each side and print |
| Several plotter layouts | Select one plotter and roll layout | Place whole pages at their original size |
| MapInfo WOR | Assign plotters and select MapInfo | Plan rotations, compare paper use and print individual strips on supported HP devices |
| Word, Excel or PowerPoint | Choose one sheet printer and the Office format | Preview and print pages, worksheets or slides |
| PowerPoint to PDF | Select Microsoft Print to PDF and PowerPoint | Save one PDF per presentation |
| Colour comparison | Open the preview and choose «Сравнить цвет…» | Compare four versions of the current side without submitting a job |

Office converts working copies to temporary PDFs. Check Word section breaks, Excel print areas and the orientation of double-sided slides. Split a batch if paper sizes differ.

## Before the first run

1. Check the device address, queue and tray under «Устройства». Use the connected queue if several paths point to the same device.
2. Select files and set the number of copies. That number applies to every selected file.
3. For scale drawings choose 100%. Use fit only when resizing is acceptable. Verify the dimensions in millimetres.
4. Click «Проверить и посмотреть». Compare pages, printed sides and sheets. Check where each new copy starts.
5. For expensive stock make a small proof first. «Отправить на печать» submits the entire reviewed batch.

## Troubleshooting

- If you can only save a draft, check the device, format and installed Office application. CorelDRAW, discs and mixed sets use draft mode.
- HP slot badges show loaded media. The enabled widths constrain the plan. Select the actual slot in the job settings.
- Check Windows, server and device queues and the output tray before resubmitting a missing job.
- To replace one damaged side or strip, locate the original path in «Статистика → Мои отправки» and check the orientation and copies.
