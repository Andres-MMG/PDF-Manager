# PDF Manager

[English](README.en.md)

PDF Manager reúne en una ficha los dos PDF que genera el escáner, uno con los frentes y otro con los reversos. La persona que revisa la ficha coloca cada reverso detrás del frente correspondiente y confirma el nombre antes de guardar. El procesamiento de los documentos y el reconocimiento de texto se realizan en el equipo.

## Probar con una ficha de ejemplo

1. Descarga el paquete para Windows 11 de 64 bits y extrae el ZIP completo. [Descargar el instalador con la documentación en español](https://github.com/Andres-MMG/PDF-Manager/releases/download/v1.0.0/PdfManager-win-x64-es.zip)
2. Abre `PdfManager\Setup.exe` y elige **Try with samples**. El editor carga dos PDF ficticios en una carpeta de prueba.
3. Arrastra un reverso hasta el lugar que le corresponde. Revisa el nombre sugerido y pulsa **Publish final PDF**. La ficha queda en `Finalizados` y los dos escaneos originales pasan a `Procesados`.

Para utilizar un escáner real, elige **Install**. La guía explica cómo configurar la carpeta y los permisos del escáner. [Guía de instalación](docs/installation.md)

## Revisar una ficha

1. Configura el escáner para guardar ambas pasadas como archivos distintos en la misma carpeta de entrada, por ejemplo `Ficha-123.pdf` y `Ficha-123 (1).pdf`. Si la segunda pasada sobrescribe la primera, se pierde el primer escaneo.
2. Abre el editor desde el icono del área de notificación de Windows. Los PDF aparecen automáticamente cuando termina la copia. Si llegan otros escaneos mientras ordenas una ficha, el editor conserva la selección y el orden que ya tienes.
3. Comprueba que los dos PDF correspondan al mismo paciente. El editor sugiere parejas cuando los nombres comparten una base, como `Ficha-123_001.pdf` y `Ficha-123_002.pdf`. Revisa **Front scan** (frentes) y **Reverse scan** (reversos). Si el archivo de mayor tamaño y el primero escaneado son distintos, confirma cuál contiene los frentes. También puedes seleccionar la pareja manualmente.
4. Arrastra cada reverso. Una miniatura semitransparente sigue el cursor y la línea azul indica la posición final. Puedes soltar la página en el espacio entre dos hojas o en la mitad izquierda o derecha de una miniatura para insertarla antes o después.
5. Revisa **Final filename (.pdf)**. El editor intenta leer los nombres y apellidos de la cédula de identidad chilena en la primera página del escaneo de frentes. Si la copia es poco legible, puedes corregir o escribir el nombre.
6. Pulsa **Publish final PDF**. Si ya existe una ficha con ese nombre, el programa añade un número al nuevo archivo. El servicio vigila la carpeta de entrada aunque cierres la ventana del editor.

## Compilar y crear el paquete

En Windows de 64 bits, instala el SDK de .NET 10 y ejecuta estos comandos desde la raíz del proyecto.

```powershell
dotnet test PdfManager.slnx
.\scripts\Publish.ps1
```

El script muestra la ruta del ZIP que genera en `artifacts\release-…\`. El paquete incluye los entornos de ejecución del servicio y del editor. PDF Manager usa Windows Forms, Dapper, SQLite y PdfPig. Puedes usarlo sin crear una cuenta ni comprar una licencia del producto.
