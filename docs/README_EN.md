# Audion Print Tools 1.0.0

[English README](README_EN.md) · [User Guide](USER_GUIDE_EN.md) | [Русский README](README_RU.md) · [Руководство](USER_GUIDE_RU.md)

Preview both sides of a print job, plan MapInfo strips across plotter rolls and check paper use before sending a job.

Open Start.exe on Windows x64 with the .NET 10 runtime installed. Run print_cli.cmd self-test in the application folder for an offline check. The download includes SKILL.md for agent-assisted setup.

[CLI reference in Russian](CLI.md)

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
5. Confirm the job after checking the preview. For expensive media, start with a [small proof](PROOFS_RU.md).

## Troubleshooting

- **Only Save draft is available.** Check the selected printer and format. The app can save drafts for Office, CorelDRAW and discs. Export to PDF in the source application for paper output.
- **The job needs a different roll.** The top badges show loaded media. Planner checkboxes control the widths you allow. Pick the actual roll slot in the job settings.
- **A job disappeared.** Check the Windows, server and device queues and inspect the output before retrying.
- **One side is damaged.** Find the original path in «Статистика → Мои отправки». Prepare a replacement side or strip. Check orientation and copy count before sending.
