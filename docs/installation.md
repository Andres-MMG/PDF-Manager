# Instalación de PDF Manager en Windows

[English](installation.en.md)

El MSI enlazado es la versión publicada 1.0.0. La configuración de carpeta y las etiquetas del editor en español corresponden a la versión local 1.0.2.

## Instalar en el equipo del escáner

1. Descarga el instalador y ábrelo desde la sesión del operador. Incluye el editor, el servicio y los componentes de .NET. [Descargar PDF Manager para Windows x64 (.msi)](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.0/PDF-Manager-1.0.0-win-x64.msi)
2. Completa el asistente en español. Windows requiere permisos de administrador para registrar el servicio. Configura el escáner para escribir en `C:\EscanerPDF` si Windows está en la unidad C.
3. Abre **PDF Manager** desde Inicio para revisar las fichas. En los siguientes inicios de sesión del operador, el editor arranca en el área de notificación. El servicio vigila la entrada desde que arranca Windows.

### Instalación silenciosa del MSI

Desde una consola de PowerShell **ya elevada**, en la carpeta donde se descargó el MSI:

```powershell
msiexec.exe /i "PDF-Manager-1.0.0-win-x64.msi" /qn /norestart /L*v "$env:TEMP\PDF-Manager-MSI.log"
```

El modo silencioso guarda el registro en la carpeta temporal del usuario. En despliegues con una cuenta administrativa distinta del operador, añade `OPERATOR_SID=S-1-…` con el SID real del operador. El operador puede consultar su SID con `whoami /user` en su sesión. Para desinstalar, selecciona **PDF Manager** en **Configuración → Aplicaciones → Aplicaciones instaladas**. Las fichas y los escaneos se conservan.

Si el servicio ya está instalado con el ZIP anterior, utiliza su desinstalador antes de migrar al MSI. Si el escáner tiene una ruta personalizada, comprueba la ruta configurada antes de cambiar de instalador. El MSI utiliza la carpeta `EscanerPDF` en la unidad de Windows.

El MSI conserva las carpetas existentes y comprueba sus permisos. Si falla la preparación del buzón, revisa el registro de instalación y el **Visor de eventos → Registros de Windows → Aplicación**, origen **PdfManager Service**, evento **1001**. La distribución v1.0.0 carece de firma Authenticode. Puedes verificar el archivo contra la [suma SHA-256 publicada](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.0/SHA256SUMS-msi.txt).

## Elegir la carpeta vigilada en la versión 1.0.2

1. En el editor, abre **Configuración**. Copia los dos PDF en la ruta que indica **Carpeta vigilada**. Esa es también la ruta de salida que debes indicar en el escáner.
2. Para cambiarla, pulsa **Examinar…**, selecciona una carpeta local dedicada y pulsa **Guardar**. El servicio instalado vigila la carpeta seleccionada para el equipo. Windows puede solicitar permisos de administrador. En una prueba, el cambio se aplica al monitor de esa prueba con los permisos de tu usuario.
3. Los documentos pendientes, `Finalizados` y `Procesados` de la ubicación anterior se conservan allí. Guarda las ediciones de la ficha actual antes de cambiar de carpeta. Puedes volver a la anterior para continuar con los escaneos pendientes.

**Tamaño de las miniaturas** se guarda en Configuración como preferencia del usuario. Para revisar detalles de una hoja, haz doble clic en la miniatura y usa **Acercar**, **Alejar** o **Ajustar a la ventana**. Arrastra la hoja ampliada con el botón izquierdo para desplazarte.

## Paquete ZIP con documentos de prueba

Extrae el ZIP completo y abre `PdfManager\Setup.exe` desde la sesión de Windows de la persona que revisará las fichas. **Probar con ejemplos** (**Try with samples** en el ZIP 1.0.0) abre la prueba con dos documentos ficticios. Las instrucciones que siguen corresponden a ese paquete.

## Probar antes de instalar

1. En **Setup.exe**, selecciona **Probar con ejemplos**. Se abren el editor y una carpeta de prueba independiente. El vigilante y el editor se ejecutan con tu usuario.
2. Espera a que aparezcan los dos escaneos. Arrastra un reverso, comprueba el nombre propuesto y pulsa **Guardar ficha** (**Publish final PDF** en el ZIP 1.0.0).
3. Abre `Finalizados` en la carpeta de prueba para ver la ficha. En `Procesados` encontrarás los dos PDF que se usaron para crearla.
4. Para terminar la prueba, abre el menú del icono del editor en el área de notificación y selecciona **Salir** (**Exit** en el ZIP 1.0.0).

## Preparar el equipo del escáner

- Usa Windows 11 de 64 bits. El ZIP incluye el entorno de ejecución de .NET para el servicio y el de Windows Desktop para el editor.
- La instalación y la desinstalación del servicio requieren permisos de administrador.
- Dedica una carpeta local en un volumen NTFS a los PDF de entrada. Elige una carpeta distinta de la raíz del disco, de los directorios de usuario compartidos y de las rutas de red.
- Configura el escáner para escribir cada pasada con un nombre distinto directamente en esa carpeta. El servicio espera a que el archivo lleve al menos dos segundos sin cambios antes de aceptarlo.
- El editor lee la cédula de la primera página de los frentes en el equipo. Si necesita reconocer una fotocopia, usa el OCR de Windows y da preferencia al español. Para las cédulas con banda de lectura mecánica, también incluye Tesseract y un modelo de español que ayudan a contrastar los campos impresos con esa banda. Revisa el nombre sugerido antes de guardar. Si el campo queda vacío, puedes escribirlo.

Conserva juntos los archivos extraídos del ZIP.

```text
PdfManager/
  Setup.exe
  Install.ps1
  Uninstall.ps1
  samples/
  service/PdfManager.Service.exe
  desktop/PdfManager.Desktop.exe
```

## Instalar y conectar el escáner

1. Abre **Setup.exe** desde la sesión del operador, selecciona **Instalar** (**Install** en el ZIP 1.0.0) y acepta la solicitud de administrador de Windows.
2. Configura la salida PDF del escáner en `C:\EscanerPDF` si Windows está instalado en la unidad C. Para usar otra ubicación, sigue las instrucciones de PowerShell de la sección siguiente.
3. Escanea los frentes y luego los reversos de una ficha de prueba. Abre PDF Manager desde el icono del área de notificación y comprueba que aparezcan los dos archivos.

El servicio `PdfManager` se inicia automáticamente al arrancar Windows con la cuenta `LocalService`. Después de la instalación y en cada inicio de sesión, la tarea `PdfManager Tray` ejecuta el editor con los permisos limitados del operador. El argumento `--tray` abre el editor en el área de notificación.

## Instalar desde una sesión remota sin pulsar «Aceptar»

En el equipo del escáner, utiliza una consola de PowerShell **que ya tenga permisos de administrador**. Entra en la carpeta extraída que contiene `Install.ps1` y ejecuta el siguiente bloque. Instala el servicio con inicio automático y registra el icono para el usuario que ejecuta el comando. Si la sesión administrativa pertenece a otra cuenta, agrega `-Operator 'EQUIPO\usuario'` después de la ruta de entrada y sustituye el ejemplo por la cuenta que usará el editor.

```powershell
$log = Join-Path $env:TEMP 'PdfManager-install.log'
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File .\Install.ps1 -Inbox 'C:\EscanerPDF' *> $log
if ($LASTEXITCODE -eq 0) { Get-Service PdfManager } else { Get-Content -LiteralPath $log -Tail 20 }
```

En una instalación correcta, el servicio figura como `Running` (en ejecución). Si `Setup.exe` mostró «código de salida 1» o «exit code 1», ese aviso solo indica que la instalación falló. La última línea del bloque anterior muestra el detalle de PowerShell en caso de error. Si la cuenta remota tiene permisos estándar, un administrador debe ejecutar el bloque desde una sesión elevada.

## Elegir otra carpeta o cuenta

Abre PowerShell como administrador en la carpeta extraída que contiene `Install.ps1`. Este comando crea una carpeta de entrada dedicada.

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox'
```

Para asignar el editor a otra cuenta de Windows, indica el operador con `-Operator`.

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox' -Operator 'CONTOSO\scan.operator'
```

Al crear la carpeta, el instalador concede acceso al operador, a `NT AUTHORITY\LOCAL SERVICE`, a `SYSTEM` y a los administradores locales. También crea y protege `.pdfmanager` (estado del programa), `Finalizados` (fichas publicadas) y `Procesados` (escaneos archivados).

### Reutilizar una carpeta existente

Si el registro indica `Refusing to modify an existing inbox`, la carpeta elegida ya existe. Comprueba que sea la entrada dedicada del escáner y revisa sus permisos. Si es la carpeta correcta, puedes reutilizarla agregando `-UseExistingProvisionedInbox` al comando de instalación, antes de `*> $log` si guardas el registro.

```powershell
.\Install.ps1 -Inbox 'D:\Scanner\Inbox' -UseExistingProvisionedInbox
```

El instalador mantiene el propietario, las cuentas del escáner y los grupos existentes. Avisa si los permisos son demasiado amplios y añade los que necesitan el servicio y el operador.

### Dar acceso a la cuenta del escáner

Si el escáner escribe con una cuenta distinta, concede a esa cuenta o grupo el permiso **Modificar** en la carpeta de entrada. Sustituye la ruta y el grupo del ejemplo por los del equipo.

```powershell
icacls 'D:\Scanner\Inbox' /grant 'CONTOSO\scanner-writers:(OI)(CI)M'
```

Mantén protegidas las subcarpetas `.pdfmanager`, `Finalizados` y `Procesados`. El escáner solo necesita entregar archivos en la entrada.

## Comprobar el servicio y la recuperación

El servicio guarda la ruta de entrada en la propiedad `Inbox` de `%ProgramData%\PdfManager\settings.json`. En una reinstalación, el instalador conserva esa configuración si corresponde a la misma carpeta. Si la ruta es distinta o inválida, detiene la instalación.

Al arrancar y en cada ciclo, el servicio intenta recuperar las publicaciones interrumpidas y después busca PDF nuevos, incluidos los que ya estaban en la carpeta. Si falla el archivado de una ficha, puede seguir detectando otras. Los errores de detección se vuelven a intentar en el siguiente ciclo. El servicio registra los fallos con mensajes genéricos para proteger los nombres de los pacientes.

Puedes hacer una sola pasada en primer plano desde el paquete extraído.

```powershell
.\service\PdfManager.Service.exe --once --inbox 'D:\Scanner\Inbox'
```

`--once` ejecuta la recuperación y la detección, y luego termina. Sin `--inbox`, el servicio usa la carpeta configurada.

## Desinstalar

Ejecuta el script de desinstalación desde la carpeta extraída del paquete, en una ventana de PowerShell con permisos de administrador.

```powershell
.\Uninstall.ps1
```

La desinstalación retira el servicio, la tarea de inicio de sesión y los archivos instalados del programa. La carpeta de entrada, las fichas de `Finalizados`, los escaneos de `Procesados`, el estado de `.pdfmanager` y `%ProgramData%\PdfManager\settings.json` se conservan.
