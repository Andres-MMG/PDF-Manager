# PDF Manager

[English](README.en.md)

PDF Manager se desarrolló para el equipo de Clínica Apoquindo (Clínicas Planas) que digitaliza fichas de pacientes en Windows. Reúne los frentes y reversos escaneados en dos pasadas y permite guardar una sola ficha con las páginas en el orden que tenían en papel.

**[Descargar el instalador de PDF Manager para Windows 11 de 64 bits (.msi)](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.2/PDF-Manager-1.0.2-win-x64.msi)**

Abre el archivo con doble clic para instalar el servicio y el editor. El asistente está en español e incluye .NET. En un equipo con Windows en la unidad C, configura el escáner para guardar los PDF en `C:\EscanerPDF`. [Instalación silenciosa y desinstalación](docs/installation.md)

La versión 1.0.2 incluye el editor en español. La barra de acciones combina iconos con texto y destaca **Guardar ficha**. En el visor, abre el porcentaje de zoom para elegir una ampliación exacta.

## Cómo preparar la ficha en el escáner

1. Coloca **la fotocopia legible del frente de la cédula de identidad chilena del paciente como primera hoja**. El editor lee esa página para sugerir el nombre del PDF final. La persona que revisa la ficha puede corregirlo antes de guardar.
2. Escanea los frentes de toda la ficha en una primera pasada. Luego separa las hojas impresas por ambos lados y escanea solo sus reversos en una segunda pasada. Guarda las dos pasadas como PDF distintos en la carpeta de entrada. Puedes conservar los nombres con fecha y hora que genera el escáner.
3. En el editor, arrastra cada reverso detrás de su propio frente. Por ejemplo, si solo las hojas 2 y 5 tienen reverso, inserta el primero después del frente 2 y el segundo después del frente 5.

## Requisitos que dieron origen al programa

- Vigilar la carpeta desde el arranque de Windows y mostrar los PDF en el editor en cuanto termine la copia, sin pulsar **Actualizar**.
- Proponer el archivo de mayor tamaño como el de frentes y dejar el otro al final para su revisión. Si el tamaño y el orden de escaneo se contradicen, el operador confirma cuál va primero.
- Permitir la revisión desde el icono del área de notificación. Tanto la lectura de la cédula como el procesamiento de la ficha se realizan en el equipo.
- Guardar la ficha en `Finalizados` y, una vez publicada, retirar los dos escaneos de la entrada y archivarlos en `Procesados`.

## Probar con una ficha de ejemplo

1. Descarga el paquete para Windows 11 de 64 bits y extrae el ZIP completo. [Descargar el instalador con la documentación en español](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.0/PdfManager-win-x64-es.zip)
2. Abre `PdfManager\Setup.exe` y elige **Probar con ejemplos** (**Try with samples** en el ZIP 1.0.0). El editor carga dos PDF ficticios en una carpeta de prueba.
3. Arrastra un reverso hasta el lugar que le corresponde. Revisa el nombre sugerido y pulsa **Guardar ficha** (**Publish final PDF** en el ZIP 1.0.0). La ficha queda en `Finalizados` y los dos escaneos originales pasan a `Procesados`.

Para pasar de la prueba al uso con el escáner, instala el MSI enlazado al principio de esta página.

## Revisar una ficha

1. Configura el escáner para guardar ambas pasadas como archivos distintos en la misma carpeta de entrada, por ejemplo `Ficha-123.pdf` y `Ficha-123 (1).pdf`. Si la segunda pasada sobrescribe la primera, se pierde el primer escaneo.
2. Abre el editor desde el icono del área de notificación de Windows. Los PDF aparecen automáticamente cuando termina la copia. Si llegan otros escaneos mientras ordenas una ficha, el editor conserva la selección y el orden que ya tienes.
3. Trabaja con una ficha a la vez. Si solo hay dos PDF y sus nombres indican la fecha y hora del escaneo (por ejemplo, `202601151030.pdf` y `202601151031.pdf`), el editor los carga automáticamente cuando la primera pasada tiene más páginas y pesa más. Puedes copiarlos en cualquier orden. El editor también reconoce sufijos como `Ficha-123_001.pdf` y `Ficha-123_002.pdf`. Comprueba que ambas pasadas correspondan al mismo paciente. Si el orden es ambiguo, selecciona **Frentes** y **Reversos**.
4. Arrastra cada reverso. Una miniatura semitransparente sigue el cursor y la línea azul indica la posición final. Puedes soltar la página en el espacio entre dos hojas o en la mitad izquierda o derecha de una miniatura para insertarla antes o después.
5. Revisa **Nombre de la ficha (.pdf)**. El editor intenta leer los nombres y apellidos de la cédula de identidad chilena en la primera página del escaneo de frentes. Si la copia es poco legible, puedes corregir o escribir el nombre.
6. Pulsa **Guardar ficha**. Si ya existe una ficha con ese nombre, el programa añade un número al nuevo archivo. El servicio vigila la carpeta de entrada aunque cierres la ventana del editor.

## Carpeta vigilada y tamaño de las miniaturas

En el editor 1.0.2, abre **Configuración**. **Carpeta vigilada** muestra la ruta donde debes guardar los PDF del escáner. Para cambiarla, pulsa **Examinar…**, elige una carpeta local dedicada y pulsa **Guardar**. Configura el escáner para que use esa misma ruta. Los documentos anteriores permanecen en su carpeta. Si estás editando una ficha, guárdala antes de cambiar de ubicación.

En esa misma ventana, **Tamaño de las miniaturas** ajusta la cuadrícula del editor. Para ampliar una página individual, haz doble clic en su miniatura. Usa **Acercar**, **Alejar** o **Ajustar a la ventana**. Cuando la hoja ampliada sobresale de la ventana, mantén presionado el botón izquierdo y arrástrala para ver otras zonas.

## Compilar y crear el paquete

En Windows de 64 bits, instala el SDK de .NET 10. Para crear el paquete, instala también las herramientas de C++ x64 de Visual Studio con los redistribuibles. Ejecuta estos comandos desde la raíz del proyecto.

```powershell
dotnet test PdfManager.slnx
.\scripts\Publish.ps1
```

El script usa `dotnet publish` para generar el servicio y el editor con sus entornos de ejecución incluidos. Muestra la ruta del ZIP en `artifacts\release-…\`. En el equipo del escáner, el instalador registra el servicio para que arranque con Windows, configura los permisos de las carpetas y programa el inicio del icono al entrar el operador.

PDF Manager usa Windows Forms, Dapper, SQLite y PdfPig. Puedes usarlo sin crear una cuenta ni comprar una licencia del producto.

Para compilar el MSI, usa WiX 4.0.6 con su extensión de interfaz en Windows x64. Ejecuta `scripts\Build-Msi.ps1` con `-PackageRoot` apuntando a la carpeta `PdfManager` generada por `Publish.ps1`, `-OutputPath` con la ruta del nuevo MSI, `-WixPath` con la ruta de `wix.exe` y `-UiExtension` con la ruta de `WixToolset.UI.wixext.dll` de la misma versión.
