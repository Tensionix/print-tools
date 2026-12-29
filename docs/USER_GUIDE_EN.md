# Audion Print Tools 1.2.0 · operator guide

[Quick start](README_EN.md) · [CLI reference in Russian](CLI.md) · [Русский](USER_GUIDE_RU.md)

**Contents**

- [Open a job](#open-a-job)
- [Choose a printer and document type](#choose-a-printer-and-document-type)
- [Plan a plotter run](#plan-a-plotter-run)
- [Pack whole pages on a roll](#pack-whole-pages-on-a-roll)
- [Print PDF files and images](#print-pdf-files-and-images)
- [Presentations, documents and spreadsheets](#presentations-documents-and-spreadsheets)
- [Kyocera paper and quality](#kyocera-paper-and-quality)
- [HP DesignJet quality](#hp-designjet-quality)
- [Prepare a WOR layout](#prepare-a-wor-layout)
- [Adjust individual reports](#adjust-individual-reports)
- [Print WOR strips through MapInfo](#print-wor-strips-through-mapinfo)
- [Check ink and toner](#check-ink-and-toner)
- [Check the printer catalogue and queues](#check-the-printer-catalogue-and-queues)
- [Reprint from the job history](#reprint-from-the-job-history)
- [Devices and presets](#devices-and-presets)
- [Roll use and statistics](#roll-use-and-statistics)
- [Apply HP measurements and recalculate](#apply-hp-measurements-and-recalculate)
- [Check the sample plan](#check-the-sample-plan)
- [A1 proof on a configured workstation](#a1-proof-on-a-configured-workstation)
- [Prepare a job with an agent](#prepare-a-job-with-an-agent)
- [CLI](#cli)
- [Limits](#limits)
- [Licence and build](#licence-and-build)

## Open a job

Run Start.exe. Keep the App folder next to the launcher. In the Print tab («Печать»), select the device or plotter group, document type, profile and copies. The copy count applies to every selected document. A local preset refers to one Windows queue and driver version. Selecting it does not change Windows defaults.

## Choose a printer and document type

For other combinations, select files or add matching files from a folder. Subfolders are excluded. The page range applies to each selected document. Each document and copy starts on a new sheet. Counts based on entered ranges are provisional.

Sheet formats and trays come from the selected driver. Duplex and colour controls depend on reported capabilities. For a compatible Canon iP7200 job, choose CD/DVD to edit the diameters and centre offsets. Calibrate these values for the actual media before production.

Save the draft as JSON and reopen it using the draft button. It stores paths and settings. Use «Статистика → Мои отправки» to locate the original paths and review a reprint. «Допечатать сторону…» prepares one single-sided copy of the selected side. The source files must still be available. A Windows job ID confirms submission only. CorelDRAW, mixed documents and discs support drafts only.

## Plan a plotter run

Choose MapInfo and open the required WOR files. Check the reports to include. Click a report name to inspect its dimensions and layout options. The diagram shows sheet geometry. Cached previews may be outdated if external tables changed.

1. Choose automatic assignment, the left or right plotter, or both. Enter each roll balance in metres. A blank field means unknown. Zero means empty.
2. Keep 100% for scale drawings. Fit to width can change the printed scale. By default, adjacent strips meet edge to edge with 0 mm overlap. Enter a positive overlap only if you need a shared strip. Check rotation, strip widths, seam length and the title block.
3. Compare the installed media with the paper mode requested for the selected sheet. The green indicator identifies the active roll reported by HP. Applying a measurement to the plan requires a separate choice.
4. Check the total feed, number of cuts, warnings and replacement rolls. Save the calculation as JSON. Reopening the plan requires the original workspaces.

## Pack whole pages on a roll

Select a specific plotter and «Раскладка на рулоне». Add PDF, JPEG, PNG or TIFF files. Each page keeps its entire rectangle and original dimensions. Verify image DPI or specify a known value. Set the usable width, maximum strip length, gap and rotation. Review every strip. A temporary driver form can be longer than the artwork because of printer margins and minimum dimensions.

For a specific source choose «Рулон» and its number. The top badges show the loaded paper and measured stock. «Доступные рулоны для расчёта» controls the widths the planner may use. Check the requested paper mode against the roll actually loaded. If you need to reload a busy device, wait for the current job to finish.

## Print PDF files and images

### Colour and brightness

Choose one Windows queue and paper media. Add files, check the desired entries and set copies. Page ranges apply to every PDF or multipage TIFF. For a plotter, select a driver paper size, automatic width and a whole sheet. Use a driver preset for special paper settings. On supported HP plotters, automatic selection favours the fullest suitable roll. Open «Цвет и яркость» for ICC options. «Драйвер» is the default. Select raster output for PDF or Office when using ICC. Images use embedded ICC data unless you specify an input profile. Untagged RGB defaults to sRGB. Untagged CMYK requires an explicit source profile. Use «Сравнить цвет…» to compare the current side without Audion ICC, in sRGB, with a U.S. Web Coated (SWOP) v2 proof and with Coated FOGRA39. The final GDI bitmap is RGB. Windows ICM is disabled on that device context. Check the driver's own correction separately. Adobe profiles are installed separately.

For PDF, choose CropBox or MediaBox. Native PDFium output uses GDI, which may rasterize elements. Set brightness to zero for native PDF. Select raster mode for brightness changes. For large images try direct WIC output first. With the default driver colour setting, the optional temporary PDF embeds eligible JPEG data unchanged and uses lossless compression for other images after compositing onto white in 8-bit RGB.

### Preview and placement

The right pane previews each physical side for a single printer and PDF or image input. Gray borders show unprintable margins. Totals include copies. Use «Размещение» for 1, 2, 4, 6, 9 or 16 pages per side and scaling in tenths of a percent. Booklets pad each file to a multiple of four pages and use landscape, short-edge duplex. Image grids can repeat one picture or combine several files. Set cell dimensions, margins and gaps in millimetres. Allow at least 1 mm of margin and 2 mm between cells for cut marks.

Open «Бумага и качество» to choose the tray, paper and duplex. Kyocera reports available materials and quality controls. The driver must confirm requested options. «Сохранить пресет…» stores layout and driver settings for this queue and document type, leaving files, ranges and copy counts out.

Click «Проверить и посмотреть» to check every selected page, preview the printable area and review scaling. At 100% an oversized page stops preparation. Only «Отправить на печать» sends the whole batch. Collated copies use separate jobs. Uncollated copies repeat each sheet with its reverse side. Check the queue before retrying. Job receipts are stored in Local/document-jobs. Physical delivery remains unverified. Use `print_cli.cmd document-proof draft.json` for a read-only check.

## Presentations, documents and spreadsheets

### Print slides on both sides

Use Microsoft Print to PDF and the PowerPoint format to save one PDF per presentation. Desktop PowerPoint and the required fonts must be installed. Review the resulting PDF and select the physical printer. For a landscape presentation choose A4, fit, one slide per side and short-edge duplex. Ensure the first sheet contains pages 1 and 2. Separate single-page files start new jobs. Combine them into one PDF first if they belong on opposite sides of the same sheet.

### Print from Word, Excel or PowerPoint

For Word, Excel or PowerPoint, select a single sheet printer and click «Проверить и посмотреть». Installed desktop Office apps open temporary copies of trusted files and export local PDFs. The preview shows the selected printer's margins, sides, scale and sheet count. Check the copies and duplex setting, then choose «Отправить на печать» to send the entire selection. The app checks the source files and driver again and renders the same PDFs shown in the preview. One paper size applies to the entire batch. Close the preview to leave the queue untouched. The separate PowerPoint to Microsoft Print to PDF route uses a virtual print queue.

Word can retain section sizes or repaginate a copy using the chosen paper size. Excel uses visible worksheet tabs in workbook order, saved print areas or used cells, and separate fit-to-width and fit-to-page modes. PowerPoint can include hidden slides, frame slides, show notes or arrange up to nine slides per side. A new file starts on a fresh sheet. Check linked content and fonts in the preview.

## Kyocera paper and quality

For Kyocera KX, set EcoPrint explicitly and check the level in the driver. Disable forced black text if coloured lettering must retain its colour. A preconverted chart with several sets of colour patches tests file preparation. To compare printer colour modes, print the same source separately with each mode.

Choose Cardstock directly under Media type when the driver supports it. Expand the device and its paper list to review tray assignments and custom media. Refresh to poll again. Weight ranges describe printer settings. Check the stock packaging before printing. Unknown codes are displayed without estimated ranges. Gloss is a separate setting.

## HP DesignJet quality

Choose the specific plotter and open «Бумага и качество». Pick the medium before choosing quality. The available settings depend on the driver and medium. For MapInfo, select a slot to see the quality control. The setting applies to all copies. The driver determines DPI independently. Resolve any conflict with the driver before proceeding.

## Prepare a WOR layout

Select the reports and copies, enter the usable widths and check the scale. Compare rotations and seams on the diagram. Check which strip contains the title block. Save the plan alongside the original workspaces.

## Adjust individual reports

### Check the width of each strip

Under a multi-strip preview, choose **Равномерно** (balanced, default) for easier handling or **Полные полосы + хвост** (fill the leading strips) for a sheet with large solid areas. The choice applies to all copies of the selected report. With 900 mm available, a 2400 mm drawing can be divided into 800 + 800 + 800 mm or 900 + 900 + 600 mm. Both use the same roll length. Moving a seam switches to manual placement.

Each strip shows the percentage of usable width occupied after edge reserves. Green indicates at least 95%. This measures geometry only. It cannot predict ink coverage or paper deformation.

On the HP 7100, the maximum widths for two strips without overlap or extra edge reserves are 1198, 1808 and 2112 mm on full-width 610, 914 and 1067 mm rolls. The standard planning limits for a pair are 1190, 1800 and 2100 mm. Refresh the slot reading after reloading. Each strip must fit between its own driver margins.

Hover over the width below the diagram for the breakdown. At 100% scale even a small excess can cause clipping or an extra page. If the printable width falls to 1051 mm, the planner divides a 2112 mm drawing into three 704 mm strips on that roll in the same orientation. Check other orientations or rolls before choosing the layout.

Use each report row to select the seam direction and the plotter or width. The first button shows the number of strips and their length. «Авто» locks the current choice and «Фикс.» returns that report to automatic selection. Save the plan to keep the overrides. A 1500 mm square normally uses two horizontal strips of 750 × 1500 mm on a 914 mm roll. A 3000 × 1700 mm drawing uses three vertical strips on 1067 mm stock. The planning thresholds are 1700 mm for comfortable handling, 2000 mm for one operator and 2200 mm for a pair.

## Print WOR strips through MapInfo

For a trusted classic WOR, use **Печать WOR** at 100% on HP 7100 L/R. Choose reports, copies and strips. **Проверить в MapInfo** stages a temporary layout and local TAB copies, verifies the temporary form and margins through MapInfo 15 x86, then closes the session without printing. Review the stock and any warnings. Only **К отправке… → Печатать** releases the selected series.

Check the source slot, medium and quality in the per-strip MapInfo dialog. Keep the form, orientation, scale, printer and one copy. Without the dialog the driver chooses its defaults. Audion brightness and ICC adjustments do not apply. Stop takes effect between submissions. If Windows acceptance is uncertain, inspect the queue and paper before retrying. Physical registration of the new direct path still requires a paper test.

## Check ink and toner

The Devices tab groups direct and shared queues by known IP. Review model conflicts before connecting. Cartridge bars follow the ink colour. A remaining level of 2–5% shows a warning, 1% is critical and 0% calls for replacement. A dash means unavailable.

## Check the printer catalogue and queues

Use the queue tab to review Windows, server and supported device jobs. The statistics tab separates projected use from confirmed consumption. The dedicated A1 proof is limited to the configured test report and supported HP devices. Check the previous attempt before starting another proof.

## Reprint from the job history

Use «Статистика → Мои отправки» to locate a source by its original path and prepare a replacement side, strip or full set. Confirm the file and orientation. Missing or changed source files require review. For an acknowledged direct WOR submission with saved settings, right-click and select «Допечатать полосу…». For a saved plan, open «Раскладка», select the report and original copy, then choose «Допечатать…» beside the strip. «Сохранить план» still saves geometry only.

### Replace one damaged MapInfo strip

The green area marks the replacement in the original sheet orientation. Only one copy of that strip is prepared at 100% with the saved seams, overlap and feed allowances. Run «Проверить в MapInfo» again. Direct receipts allow checks of TAB definitions and linked file paths, sizes and timestamps. Saved layouts lack those signatures, so compare the data with the original print. Confirm separately and check slot, medium, quality and one copy in MapInfo. If Windows acceptance is unknown, inspect the queue and paper before retrying.

## Devices and presets

Match the queue name, device address and driver version. If two identical printers have different trays, verify the feed on each one. Save a separate preset for each device and document type. Recheck it after changing a driver.

## Roll use and statistics

Use «Расход бумаги по рабочей ширине» to compare cut count, average length and total paper use. Review projected and recorded use separately. Keep the original file paths for later reprints.

## Apply HP measurements and recalculate

Use the slot badge or «Считать HP» to inspect the measured width. Check the reading before applying it. Verify the recalculated usable width, cuts and seams. A media reading alone does not select a tray.

### Feed for an individual sheet

Select the slot and requested paper mode for the sheet. Check them against the loaded medium before confirming. The green badge identifies the active slot reported by the printer.

## Check the sample plan

For the supplied two-sheet example, use two copies, automatic rotation, zero overlap and zero allowances. Disable the left plotter and roll replacement. On the right enter 2 m at 595 mm, 9 m at 900 mm and 0 m at 1050 mm. Expect six cuts totalling 10.238 m. These are sample quantities.

## A1 proof on a configured workstation

This workflow requires the reference project and compatible queues. Select «Проба A1» and «Проверить без печати». Check the selected slot, A1 dimensions and the previous attempt. Only send a proof after confirming the device and paper.

## Prepare a job with an agent

Open SKILL.md at the program root. Give the agent the file type, target queue, copies, paper size and scale. Ask for a preview or calculation first. Check the original files and the job summary before authorising any submission.

## CLI

Run the commands below from the application folder. See the [command reference](CLI.md) for arguments and JSON formats.

~~~powershell
.\print_cli.cmd printers
.\print_cli.cmd widths
.\print_cli.cmd queue
.\print_cli.cmd document-proof draft.json
~~~

## Limits

The layout calculation considers up to two plotters and three working widths per plotter. It supports up to 50 sets and 200 reports including copies. A search limit warning means the result covers the candidates considered. Queue acceptance alone does not confirm physical delivery.

## Licence and build

Original code is licensed under Apache-2.0. See LICENSE and NOTICE. Build.cmd verifies the Windows x64 PDFium archive by SHA-256 and downloads it when missing. Keep App/third-party/pdfium with the published application.

The Full archive runs on Windows x64 with .NET 10. To build from source use the .NET 10 SDK. Keep the Little CMS 2.20 licence in App/third-party/lcms2. Install ICC profiles separately.

### Cleanup before transferring a project

Build.cmd publishes the application and rebuilds the launcher. Run CleanUp.cmd --dry-run first. Back up files from input, output and working folders before confirming cleanup. CleanUp.cmd empties input, output, work, workspace, logs, report, runtime, wheelhouse and install\download. It also recycles generated compilation folders and top-level build and dist. App, Start.exe, source files, configuration, licences, documentation and Local are preserved. Exclude Local when transferring the project. After cleanup, rebuilding requires network access for PDFium and any uncached NuGet packages. The alternative entry points are builder_main.cmd and cleanup_project.cmd.
