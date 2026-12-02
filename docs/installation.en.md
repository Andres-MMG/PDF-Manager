# Installation

[Español](installation.md)

The download link points to published version 1.0.0. Folder settings and the Spanish editor labels below apply to local version 1.0.2.

## Install the Windows x64 MSI

Open the MSI from the scanner operator's session and follow the Spanish wizard. The package includes .NET, the automatic Windows service and the editor. Point the scanner at `C:\EscanerPDF` when Windows is on drive C. Open **PDF Manager** from Start. The operator's tray icon appears at subsequent sign-ins. [Download the offline MSI](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.0/PDF-Manager-1.0.0-win-x64.msi)

For an unattended installation, use an already elevated PowerShell session in the download directory.

```powershell
msiexec.exe /i "PDF-Manager-1.0.0-win-x64.msi" /qn /norestart /L*v "$env:TEMP\PDF-Manager-MSI.log"
```

If installing under a deployment account, add `OPERATOR_SID=S-1-…` with the actual operator's SID. Run `whoami /user` in the operator's session to obtain it. Remove the MSI from **Settings → Apps → Installed apps**. Patient records and source scans are retained. If the ZIP version already registered the service, uninstall that version before switching. Check any custom scanner path before migrating. The MSI uses `EscanerPDF` on the Windows drive.

## Select the watched folder in version 1.0.2

1. In the editor, open **Configuración**. **Carpeta vigilada** displays the current inbox. Copy both PDFs there and point the scanner's output to that same path.
2. To switch locations, click **Examinar…**, select a dedicated local folder, then click **Guardar**. In an installation, the Windows service watches the folder for the workstation and Windows may request administrator approval. In a trial, the choice applies to that trial's watcher under the current user account.
3. Existing scans and their `Finalizados` and `Procesados` folders remain at the previous location. Save edits to the current record before switching. You can return to the previous folder to finish pending scans.

**Tamaño de las miniaturas** sets the thumbnail size for the current user. To inspect the original page, double-click its thumbnail, then use **Acercar**, **Alejar** or **Ajustar a la ventana**. Hold the left mouse button and drag an enlarged page to pan.

## ZIP package and sample trial

Extract the complete Windows x64 ZIP before opening **Setup.exe**. Keep these files together:

```
package-root/
  Setup.exe
  Install.ps1
  Uninstall.ps1
  samples/
  service/PdfManager.Service.exe
  desktop/PdfManager.Desktop.exe
```

The service is a boot-started `LocalService` process. The desktop executable runs only in the designated operator's interactive session and starts with `--tray`; a Windows service must never attempt to show the review UI.

## Prerequisites

- Windows 11 x64. The package includes the .NET runtime for the service and the Windows Desktop Runtime for the editor.
- An administrator installs or uninstalls the service.
- A dedicated NTFS inbox. Do not use a drive root, shared user folder, or network path.
- The scanner writes only to that inbox. PDF Manager waits for the core catalog's two-second file-settling rule before accepting a scan.
- The editor reads the identity card on the first page of the front scan locally. It uses Windows OCR for photocopies and prefers Spanish when available. For cards with a machine-readable zone, the included Tesseract engine and Spanish model can cross-check the printed name against that zone. Review the suggested filename before saving. If the field is empty, enter the name manually.

## Try on this PC

Open **Setup.exe** and choose **Probar con ejemplos** (**Try with samples** in the 1.0.0 ZIP). This opens a separate inbox and starts the packaged editor and watcher as the current user. The two fictitious PDFs are copied into that trial. Check the suggested name, drag a reverse page and click **Guardar ficha** (**Publish final PDF** in the 1.0.0 ZIP). Look in the trial inbox's `Finalizados` and `Procesados` folders for the results. To end the trial, choose **Salir** (**Exit** in the 1.0.0 ZIP) from the trial editor's notification-area menu.

## Install

For unattended deployment, run the following block on the scanner PC in an **already elevated PowerShell session**, from the extracted directory containing `Install.ps1`. If the deployment account differs from the person who uses the editor, add `-Operator 'COMPUTER\username'` after the inbox path and supply the actual operator account.

```powershell
$log = Join-Path $env:TEMP 'PdfManager-install.log'
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File .\Install.ps1 -Inbox 'C:\EscanerPDF' *> $log
if ($LASTEXITCODE -eq 0) { Get-Service PdfManager } else { Get-Content -LiteralPath $log -Tail 20 }
```

The service should be `Running` after installation. If Setup displayed “código de salida 1” or “exit code 1”, the log from this command gives the underlying PowerShell error. A standard user needs an administrator to run the deployment from an elevated session.

On the target PC, open **Setup.exe** from the scanner operator's Windows session. Choose **Instalar** (**Install** in the 1.0.0 ZIP) and approve Windows' administrator prompt. The default inbox is `C:\EscanerPDF` on a system with Windows on C:. Point the scanner's PDF output there. The service starts automatically at boot and the tray icon opens for the operator after installation and on subsequent sign-ins.

To choose a different dedicated inbox, run PowerShell as Administrator from the extracted package root:

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox'
```

The installer creates a previously nonexistent inbox with access only for the selected operator, `NT AUTHORITY\LOCAL SERVICE`, `SYSTEM`, and local Administrators. It also creates protected `.pdfmanager`, `Finalizados`, and `Procesados` directories so scanner identities cannot write product state or final documents. It creates the `PdfManager` service with automatic startup and a limited `PdfManager Tray` logon task for the current operator.

To install for another Windows identity, provide the identity explicitly:

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox' -Operator 'CONTOSO\scan.operator'
```

If the log says `Refusing to modify an existing inbox`, the selected directory already exists. Verify that it is the dedicated scanner inbox and review its permissions. To reuse it, add `-UseExistingProvisionedInbox` to the install command, before `*> $log` when logging. This preserves existing scanner accounts and groups, warns when their ACL is broad, and adds the necessary LocalService and operator rights.

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox' -UseExistingProvisionedInbox
```

For a newly created inbox, an administrator must grant the scanner account or scanner security group Modify rights on the inbox only. Do not grant it access to `.pdfmanager`, `Finalizados`, or `Procesados`; for example:

```powershell
icacls 'D:\Scanner\Inbox' /grant 'CONTOSO\scanner-writers:(OI)(CI)M'
```

The service configuration is written to `%ProgramData%\PdfManager\settings.json` with its single `Inbox` property. Reinstallation preserves it only when it names the same inbox; the installer refuses to replace a different or invalid configuration. Do not put patient names in the service or Windows event logs; the service logs only generic recovery and discovery failures.

## Operation and recovery

At every service start and every polling cycle, publication recovery runs independently before catalog refresh. Therefore a failed archive move does not prevent new scan discovery, and a discovery failure does not prevent recovery on the next cycle. The service enumerates scans already present at startup and retries cycles after non-cancellation errors.

For an isolated foreground check, use the same service executable without registering it:

```powershell
.\service\PdfManager.Service.exe --once --inbox 'D:\Scanner\Inbox'
```

`--once` completes one recovery and discovery pass, then exits. The normal service reads the configured inbox unless an explicit `--inbox` is supplied.

## Uninstall

Run as Administrator:

```powershell
.\Uninstall.ps1
```

Uninstall removes only the service, logon task, and installed program binaries. It intentionally leaves the inbox, `Finalizados`, `Procesados`, `.pdfmanager`, and `%ProgramData%\PdfManager\settings.json` intact.
