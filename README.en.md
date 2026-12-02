# PDF Manager

[Español](README.md)

PDF Manager was developed for the team that digitizes patient records at Clínica Apoquindo (Clínicas Planas). It combines two scanner passes into one PDF and lets the operator restore the original paper order.

**[Download the offline Windows x64 installer (.msi)](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.2/PDF-Manager-1.0.2-win-x64.msi)**. Open the MSI to install the service and editor. The wizard is in Spanish. [Unattended installation and removal](docs/installation.en.md)

Version 1.0.2 includes the Spanish editor. Its toolbar pairs icons with text and highlights **Guardar ficha**. In the viewer, open the zoom percentage to choose an exact magnification.

## Prepare the paper record

Place a legible photocopy of the front of the patient's Chilean identity card **first in the stack**. Scan all fronts, then feed only the double-sided sheets through the scanner again to capture their backs. Save each pass as a separate PDF and keep the filenames assigned by the scanner. If only sheets 2 and 5 have backs, drag each back behind its own front in the editor. The editor suggests a filename from the identity card on page one. The operator can correct it before saving.

The clinic needed the inbox watched from Windows startup, automatic updates in the tray editor, and local processing of identity cards and records. The operator reviews the larger scan first, confirms the front scan when size and scan order disagree, and places each back individually. Publishing saves the finished record in `Finalizados` and then archives both source scans in `Procesados`.

## Review a scan

1. Configure the scanner to write both passes as separate PDF files directly into the installed inbox. Each pass needs its own filename. If the scanner overwrites a file, the previous scan cannot be reconstructed.
2. Open PDF Manager from the Windows notification area. Once the service detects a finished scan, the open editor updates automatically. If another pair arrives while you are arranging pages, your current selection and page order stay in place.
3. Work with one patient record at a time. If the inbox contains just two PDFs named with scan dates and times (for example `202601151030.pdf` and `202601151031.pdf`), the editor loads both automatically when the earlier scan has more pages and bytes. You can copy them in either order. The editor also recognizes pairs such as `Case-A.pdf` and `Case-A (1).pdf`, or `Case-A_001.pdf` and `Case-A_002.pdf`. Verify the patient and cover page before saving. If the order is ambiguous, select both scans manually.
4. Review the larger PDF first and the second pass at the end. Drag a reverse page into the gap after its matching front. A translucent copy of the thumbnail follows the pointer, and a blue line shows where it will land. The left and right halves of a thumbnail also let you insert before or after that page. When size and file creation order disagree, confirm or change which file goes first.
5. Check **Nombre de la ficha (.pdf)** against the identity card on the first page of the front scan. The editor suggests the given names followed by the surnames. You can correct the suggestion or enter the name yourself if the copy is unclear.
6. Choose **Guardar ficha**. The completed file goes in `Finalizados`. If that name is already in use, the next file gets a numeric suffix. Its two source PDFs are then moved into `Procesados`. These subfolders are excluded from discovery. Closing the review window leaves the service active.

## Watched folder and thumbnail size

In the 1.0.2 editor, open **Configuración** (Settings). **Carpeta vigilada** shows where to save the scanner's PDFs. To change it, click **Examinar…**, choose a dedicated local folder, then click **Guardar**. Point the scanner at the same folder. Existing documents stay in their previous folder. Save any current edits before switching.

Use **Tamaño de las miniaturas** in the same dialog to change the grid size. To inspect a single page, double-click its thumbnail. Use **Acercar** to zoom in, **Alejar** to zoom out or **Ajustar a la ventana** to fit the page. If the enlarged page extends beyond the window, hold the left mouse button and drag to pan.

## Installation and build

For a trial with two fictitious scans, extract the release ZIP, open **Setup.exe**, and choose **Probar con ejemplos** (**Try with samples** in the 1.0.0 ZIP). For the scanner workstation, use the MSI above.

Install the .NET 10 SDK for development. Packaging also requires the Visual Studio x64 C++ build tools and their redistributable files. Run the following commands from the project root.

```powershell
dotnet test PdfManager.slnx
.\scripts\Publish.ps1
```

Run the publish script on Windows x64. It prints the path of the finished ZIP under `artifacts\release-…\`. Copy this single ZIP to the target PC. The components use .NET desktop controls, Dapper for the SQLite queue, and PdfPig for PDF page import. They require no product account or activation key.
