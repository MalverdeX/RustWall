# RustWall

Fondos de pantalla en video para Windows 11 x64. El reproductor está escrito en Rust y usa el motor multimedia de Windows. El panel de configuración está hecho en C# con WPF y se puede cerrar sin detener el fondo.

**[Descargar el instalador para Windows x64](https://github.com/MalverdeX/RustWall/releases/latest)** · [Historial de versiones](https://github.com/MalverdeX/RustWall/releases) · [Reportar un problema](https://github.com/MalverdeX/RustWall/issues)

## Tu primer fondo

1. Descarga **Instalar-RustWall.exe** en Releases. El instalador no está firmado digitalmente. Comprueba su SHA-256 antes de usarlo.
2. Abre RustWall desde Inicio y arrastra tus MP4 a la biblioteca. Se leen desde su ubicación original. No se incluyen videos.
3. Marca los archivos, ordénalos y pulsa **Aplicar fondo**. Cierra el panel cuando quieras.
4. Si quieres que el fondo vuelva al iniciar sesión, activa la opción en **Inicio**.

## Varias pantallas

| Modo | Comportamiento |
| --- | --- |
| Duplicar | Una reproducción sincronizada en todas las pantallas, con una sola pista de audio. |
| Por pantalla | Una lista independiente para cada monitor, con su propio encuadre, volumen y transiciones. |
| Copiar principal | Copia los ajustes y la lista al monitor elegido. El audio de la copia empieza silenciado. |

**Original 1:1** centra la imagen sin estirarla. Si las resoluciones no coinciden, puede dejar márgenes o recortar. Usa **Ajustar** para ver todo el cuadro o **Rellenar** para cubrir toda la pantalla. Puedes elegir corte, fundido o paso a negro, y pausar al usar batería o aplicaciones a pantalla completa.

RustWall usa los códecs de Windows. Para mayor compatibilidad se recomienda MP4 H.264 con audio AAC. Cuando cambia la disposición de monitores la reproducción puede reiniciarse. Si cambias un monitor de puerto, Windows puede asignarle otra identidad.

## Actualizar y quitar

Elige **Inicio → Detener fondo**, cierra el panel e instala la nueva versión. Las listas se guardan en `%LOCALAPPDATA%\RustWall`. Para quitar la app, desactiva el inicio automático, detén el fondo, cierra el panel y elimina su acceso de Inicio y su carpeta si ya no necesitas las listas. Los MP4 originales permanecen en su ubicación.

## Desarrollo

En Windows x64 con Rust estable, Cargo, herramientas de compilación de Windows y .NET Framework 4.8, ejecuta `.\build.ps1` desde PowerShell. El instalador queda en `dist`. Puedes verificar la instalación temporal con `.\dist\Instalar-RustWall.exe --check`. El motor usa MediaPlayer y Windows Composition. El panel y el instalador se compilan con el compilador de .NET Framework. Consulta [los avisos de terceros](THIRD-PARTY.txt).

También puedes probar [RustDock](https://github.com/MalverdeX/RustDock) para personalizar la barra de tareas.

## Licencia

El código propio de RustWall se distribuye bajo la [licencia MIT](LICENSE). Puedes usarlo, modificarlo y redistribuirlo conservando el aviso de copyright y el texto de la licencia. Los componentes de terceros conservan sus licencias originales.
