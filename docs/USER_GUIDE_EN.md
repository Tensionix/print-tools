# Audion Print Tools 1.0.0 · operator guide

[Русский](USER_GUIDE_RU.md)

[Devices and supply levels](../Assets/Devices.png)

**Contents**

- [Open a job](#open-a-job)
- [Choose the output in the Print tab](#choose-the-output-in-the-print-tab)
- [Choose a roll or tray](#choose-a-roll-or-tray)
- [Pack full pages on a roll](#pack-full-pages-on-a-roll)
- [Print PDF files and images](#print-pdf-files-and-images)
- [Print presentations, documents and spreadsheets](#print-presentations-documents-and-spreadsheets)
- [Set Kyocera paper and quality](#set-kyocera-paper-and-quality)
- [Set HP DesignJet quality](#set-hp-designjet-quality)
- [Plan a MapInfo WOR layout](#plan-a-mapinfo-wor-layout)
- [Read toner and ink levels](#read-toner-and-ink-levels)
- [Find printers and inspect queues](#find-printers-and-inspect-queues)
- [Reprint from job history](#reprint-from-job-history)
- [Manage devices and presets](#manage-devices-and-presets)
- [Track rolls, jobs and costs](#track-rolls-jobs-and-costs)
- [Use HP measurements and revise seams](#use-hp-measurements-and-revise-seams)
- [Check the reference calculation](#check-the-reference-calculation)
- [Run the dedicated A1 proof](#run-the-dedicated-a1-proof)
- [Prepare a job from chat or the CLI](#prepare-a-job-from-chat-or-the-cli)
- [CLI commands](#cli-commands)
- [Limits of version 1.0](#limits-of-version-10)
- [License, build and cleanup](#license-build-and-cleanup)

## Open a job

Run Start.exe. Keep the App folder next to the launcher. In the Print tab («Печать»), select the device or plotter group, document type, profile and copies. The copy count applies to every selected document. A local preset refers to one Windows queue and driver version. Selecting it does not change Windows defaults.

Use Windows x64 with the .NET 10 runtime. Printer support depends on installed drivers. On a new computer check the actual queue names and assign the plotters before loading a saved layout. A job draft stores settings and paths. Keep the original documents accessible.

## Choose the output in the Print tab

Choose a document type after selecting the printer. For MapInfo, select a plotter or group to calculate a layout. For PDF or image printing, select a single queue to see the physical sides. If the combination supports drafts only, save the settings and open the file in its source application for export.

For other combinations, select files or add matching files from a folder. Subfolders are excluded. The page range applies to each selected document. Each document and copy starts on a new sheet. Counts based on entered ranges are provisional.

Sheet formats and trays come from the selected driver. Duplex and colour controls depend on reported capabilities. For a compatible Canon iP7200 job, choose CD/DVD to edit the diameters and centre offsets. Calibrate these values for the actual media before production.

Save the draft as JSON and reopen it using the draft button. It stores paths and settings. Printing directly from Office, CorelDRAW, mixed documents and discs is outside this release. For Word and Excel, export to PDF in the source application and verify the page breaks.

## Choose a roll or tray

Open «Печать → Бумага и качество». On a plotter choose «Рулон». On a sheet printer choose «Лоток». Automatic selection favours the fullest suitable roll on supported HP models. A specific slot requests that feed for the job.

For a specific source choose «Рулон» and its number. The top badges show the loaded paper and measured stock. «Доступные рулоны для расчёта» controls the widths the planner may use. Check the requested paper mode against the roll actually loaded. If you need to reload a busy device, wait for the current job to finish.

If «Нужна бумага» appears, check the device, paper type and width in the preview. Calculate the required length, load the media when the slot is free and refresh the device readings before proceeding.

## Pack full pages on a roll

Select a specific plotter and «Раскладка на рулоне». Add PDF, JPEG, PNG or TIFF files. Each page keeps its entire rectangle and original dimensions. Verify image DPI or specify a known value. Set the usable width, maximum strip length, gap and rotation. Review every strip. A temporary driver form can be longer than the artwork because of printer margins and minimum dimensions.

Check the last strip as well as the first. Page packing preserves each rectangle. For drawings larger than the printable width, review orientation and paper width before sending. Use the MapInfo workflow to plan seams for a large WOR sheet.

## Print PDF files and images

Choose one Windows queue and paper media. Add files, check the desired entries and set copies. Page ranges apply to every PDF or multipage TIFF. For a plotter, select a driver paper size, automatic width and a whole sheet. Use a driver preset for special paper settings. On supported HP plotters, automatic selection favours the fullest suitable roll. Custom ICC conversion must be performed before printing.

For PDF, choose CropBox or MediaBox. Native PDFium output uses GDI, which may rasterize elements. Set brightness to zero for native PDF. Select raster mode for brightness changes. For large images try direct WIC output first. The optional temporary PDF embeds eligible JPEG data unchanged and uses lossless compression for other images after compositing onto white in 8-bit RGB.

The right pane previews each physical side for a single printer and PDF or image input. Gray borders show unprintable margins. Totals include copies. Use «Размещение» for 1, 2, 4, 6, 9 or 16 pages per side and scaling in tenths of a percent. Booklets pad each file to a multiple of four pages and use landscape, short-edge duplex. Image grids can repeat one picture or combine several files. Set cell dimensions, margins and gaps in millimetres. Allow at least 1 mm of margin and 2 mm between cells for cut marks.

Open «Бумага и качество» to choose the tray, paper and duplex. Kyocera reports available materials and quality controls. The driver must confirm requested options. «Сохранить пресет…» stores layout and driver settings for this queue and document type, leaving files, ranges and copy counts out.

Click «Проверить и посмотреть» to check every selected page, preview the printable area and review scaling. At 100% an oversized page stops preparation. Only «Отправить на печать» sends the whole batch. Collated copies use separate jobs. Uncollated copies repeat each sheet with its reverse side. Check the queue before retrying. Job receipts are stored in Local/document-jobs. Physical delivery remains unverified. Use `print_cli.cmd document-proof draft.json` for a read-only check.

## Print presentations, documents and spreadsheets

Use Microsoft Print to PDF and the PowerPoint format to save one PDF per presentation. Desktop PowerPoint and the required fonts must be installed. Review the resulting PDF and select the physical printer. For a landscape presentation choose A4, fit, one slide per side and short-edge duplex. Ensure the first sheet contains pages 1 and 2. Separate single-page files start new jobs. Combine them into one PDF first if they belong on opposite sides of the same sheet.

The PowerPoint export uses a virtual queue. Choose an existing output folder and check for duplicate file names. Review each completed PDF before printing, especially when fonts or slide sizes differ. For Word and Excel check pagination in the source application, export to PDF and select the tray and duplex settings again in PDF mode.

## Set Kyocera paper and quality

For Kyocera KX, set EcoPrint explicitly and check the level in the driver. Disable forced black text if coloured lettering must retain its colour. A preconverted chart with several sets of colour patches tests file preparation. To compare printer colour modes, print the same source separately with each mode.

On supported 5551ci drivers select «Бумага и качество → Качество Kyocera → Приоритет градации» for smooth gradients. Check the KX halftone setting in the summary. Gloss and EcoPrint remain separate settings. If the driver resets a choice, review its native dialog for this job and check the summary again. Leave Windows defaults unchanged.

## Set HP DesignJet quality

Choose the HP printer, then the paper type. In «Бумага и качество», matte photo paper offers Fast and Best. Coated paper also offers Normal. Quality applies to all copies. The driver determines the resolution.

For MapInfo the control appears after selecting an HP roll slot. The plan stores the choice for the dedicated A1 proof. Check the device response and loaded media before printing.

## Plan a MapInfo WOR layout

Choose MapInfo and open the required WOR files. Check the reports to include. Click a report name to inspect its dimensions and layout options. The diagram shows sheet geometry. Cached previews may be outdated if external tables changed.

1. Choose automatic assignment, the left or right plotter, or both. Enter each roll balance in metres. A blank field means unknown. Zero means empty.
2. Keep 100% for scale drawings. Fit to width can change the printed scale. By default, adjacent strips meet edge to edge with 0 mm overlap. Enter a positive overlap only if you need a shared strip. Check rotation, strip widths, seam length and the title block.
3. Compare the installed media with the paper mode requested for the selected sheet. The green indicator identifies the active roll reported by HP. Applying a measurement to the plan requires a separate choice.
4. Check the total feed, number of cuts, warnings and replacement rolls. Save the calculation as JSON. Reopening the plan requires the original workspaces.

Click an option on the right to lock it for all copies of the report. Select «Авто» to release that choice. Check the whole run after changing the sheet dimensions, as manual seams may need adjusting.

## Read toner and ink levels

Hover over «Устройства» for a summary of network printers requiring attention. Expand a device to see the cartridge colours and reported supply levels.

| Reading | Meaning |
|---|---|
| 6–100% | Normal reading |
| 2–5% | Low supply |
| 1% | Critical |
| 0% | Replace the cartridge |
| Dash | The sensor did not report a value |

Refresh before scheduling a long job. Check the cartridge on the device if the reading is unavailable.

## Find printers and inspect queues

Open «Устройства → Каталог» to discover installed connections, shared queues on known print servers and domain listings. The first visit to an empty catalog can start discovery automatically. Check conflicting model names before connecting to an address.

«В архив» hides a card and can be reversed. «Отключить» disconnects a shared queue locally. The server queue remains in place. Direct queues, the default printer and busy connections are protected.

Compare Windows, server and device jobs when troubleshooting. HP and Windows may assign different job numbers. Completed or cancelled jobs disappear on refresh. Check for paused jobs and paper requests before retrying.

## Reprint from job history

Open «Статистика → Мои отправки». Match the original path, printer, date and copy count. Check that the source and profile are still available. A receipt in Local/document-jobs stores page selections, settings and job numbers. The actual document remains at its original path.

For PDF or images, prepare the required side, strip or complete set. Review orientation, page numbers and copies. Changed geometry can block automatic reprints. Check older entries manually if their original dimensions are missing. Saved WOR strips produce a repair plan only.

## Manage devices and presets

Expand the exact queue under «Устройства». Even two queues for the same model can have different presets. Use «Сохранить пресет…» for the current format and driver settings. Enter a new name to keep both versions. File lists, page selections and copy counts stay with the job.

«По умолчанию в Audion» remembers the choice for this queue. «Как в Windows» clears that preference. Recheck presets after driver changes. The A1 proof has separate MapInfo settings.

## Track rolls, jobs and costs

Under «Устройства», assign L and R, select allowed rolls and media, and apply them to the current plan. «Сохранить загрузку» remembers the configuration and colour settings, excluding balances. ICC, brightness and gloss in the planner are recorded in the plan only.

The statistics tab separates planned amounts from consumption confirmed by the operator. Choose the reporting period, including both endpoints. Roll usage is based on cuts. Enter ink, toner, sheet stock and other costs per run. Totals cover only filled entries. The Bitrix24 summary rounds average length to 0.1 m.

## Use HP measurements and revise seams

Compare the active slot and measured paper width with the allowed widths. The planner subtracts both margins and rounds down to whole millimetres. Normal mode caps the result at the working widths of 595, 900 or 1050 mm. Maximum mode uses the calculated limit. For example, a 909 mm manual reading with 10.08 mm total margins gives 898 usable millimetres. Measure again after moving or changing the roll.

Use «Полные полосы + хвост» to fill the first strips before placing the remainder. «Шаг 50 мм» snaps the width to the left of the moving seam to multiples of 50 mm, including overlap. Check seams, remaining width and title-block placement after adjusting the split.

## Check the reference calculation

This example requires the two original reference sheets. Set two copies, automatic rotation, zero overlap and zero allowances. Disable L and roll replacement. On R, enter 2 m for 595 mm, 9 m for 900 mm and 0 m for 1050 mm. The expected total is six cuts and 10.238 m, enough for two sets. These are sample quantities, not live readings.

## Run the dedicated A1 proof

«Проба A1 → Проверить без печати» checks a particular reference report independently of the selected sheet or copy count. The check requires the original WOR, its linked tables and MapInfo 15.0 x86. It verifies the report and works on a copy. Other WOR projects use static planning.

Read the last attempt and check the queue before any physical proof. Confirm the HP device, paper, slot and orientation. Keep the Windows job status, printer response and inspection of the sheet separate. See the [proof procedure](PROOFS_RU.md) and [release checks](RELEASE_1_0.md) in Russian.

## Prepare a job from chat or the CLI

Open SKILL.md from the downloaded folder. Specify the files, printer and number of copies. You can prepare a request in Visualize or describe it in chat. «Передать на проверку» requests preparation only. Review the result before separately authorizing a physical print.

For a new device, inspect its exact queue name and available formats. Use the fields and choices reported by the driver. Read the [request schema and examples](CLI.md) for the JSON format.

## CLI commands

Run these commands from the application folder in PowerShell. Replace sample paths with your files. The first command runs local checks without sending a print job.

~~~powershell
.\print_cli.cmd self-test
.\print_cli.cmd devices
.\print_cli.cmd describe "Exact Windows queue name"
.\print_cli.cmd plan ".\input\sheet.wor"
.\print_cli.cmd check ".\input\plan.json"
.\print_cli.cmd capacity ".\input\stock.json"
.\print_cli.cmd document-proof ".\input\draft.json"
.\print_cli.cmd queue
.\print_cli.cmd server-queue
.\print_cli.cmd device-queue
.\print_cli.cmd supplies
~~~

Read JSON as UTF-8. For plan and check, exit code 0 means the calculation completed, 2 signals invalid input and 3 indicates a fit or format problem. Check stockConfirmed and limited as well. Capacity needs balances for every enabled roll. Pass explicit paths on a new machine.

## Limits of version 1.0

The planner reads classic MapInfo reports with static coordinates in inches, millimetres or centimetres. It estimates the frame and title block from geometry. Review objects beyond the frame and any layout that depends on script execution. A preview keyed to the WOR file may be stale if linked tables changed independently.

Printer capabilities vary with drivers and media. A saved draft, a completed calculation and a Windows queue receipt each represent a different stage. Inspect the first physical sheet before continuing an expensive run.

## License, build and cleanup

Original code is licensed under Apache-2.0. See LICENSE and NOTICE. Build.cmd verifies the Windows x64 PDFium archive by SHA-256 and downloads it when missing. Keep App/third-party/pdfium with the published application.

Use the .NET 10 SDK for a source build. The release excludes PDB files. Run builder_main.cmd verify to check the application, the CLI reference and the PDFium notices. CleanUp.cmd --build-cache --dry-run lists generated build files only.

Build.cmd publishes the application and rebuilds the launcher. Run CleanUp.cmd --dry-run first. Back up files from input, output and working folders before confirming cleanup. CleanUp.cmd empties input, output, work, workspace, logs, report, runtime, wheelhouse and install\download. It also recycles generated compilation folders and top-level build and dist. App, Start.exe, source files, configuration, licences, documentation and Local are preserved. Exclude Local when transferring the project. After cleanup, rebuilding requires network access for PDFium and any uncached NuGet packages. The alternative entry points are builder_main.cmd and cleanup_project.cmd.
