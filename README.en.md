# PDF Manager

[Español](README.md)

PDF Manager runs on a Windows scanning workstation. A Windows service picks up finished scans at boot. An operator opens the notification-area app, reviews the front and back scans, and exports the pages in the chosen order. All processing and queue storage take place on the workstation.

## Review a scan

1. Configure the scanner to write both passes as separate PDF files directly into the installed inbox. Each pass needs its own filename. If the scanner overwrites a file, the previous scan cannot be reconstructed.
2. Open PDF Manager from the Windows notification area. Once the service detects a finished scan, the open editor updates automatically. If another pair arrives while you are arranging pages, your current selection and page order stay in place.
3. Select the two scans for one patient. The app suggests a pair when exactly two names share a base, for example `Case-A.pdf` and `Case-A (1).pdf`, or `Case-A_001.pdf` and `Case-A_002.pdf`. A suggestion is a filename match. Verify the patient and the cover page before saving. Other scanner naming formats can be paired manually.
4. Review the larger PDF first and the second pass at the end. Drag a reverse page into the gap after its matching front. A translucent copy of the thumbnail follows the pointer, and a blue line shows where it will land. The left and right halves of a thumbnail also let you insert before or after that page. When size and file creation order disagree, confirm or change which file goes first.
5. Check **Final filename (.pdf)** against the identity card on the first page of the front scan. The editor suggests the given names followed by the surnames. You can correct the suggestion or enter the name yourself if the copy is unclear.
6. Choose **Publish final PDF**. The completed file goes in `Finalizados`. If that name is already in use, the next file gets a numeric suffix. Its two source PDFs are then moved into `Procesados`. These subfolders are excluded from discovery. Closing the review window leaves the service active.

## Installation and build

On Windows 11 x64, extract the whole release ZIP and open **Setup.exe**. Choose the sample trial to test the editor, or install the service and tray application for the scanner workstation. The ZIP includes both .NET runtimes and two fictitious test scans. See the [installation instructions in English](docs/installation.en.md).

For development, install the .NET 10 SDK and run:

```powershell
dotnet test PdfManager.slnx
.\scripts\Publish.ps1
```

Run the publish script on Windows x64. It prints the path of the finished ZIP under `artifacts\release-…\`. Copy this single ZIP to the target PC. The components use .NET desktop controls, Dapper for the SQLite queue, and PdfPig for PDF page import. They require no product account or activation key.
