# RustWall

Fondos de pantalla en video para Windows 11 x64. El reproductor está escrito en Rust y usa el motor multimedia de Windows. El panel de configuración está hecho en C# con WPF y se puede cerrar sin detener el fondo.

**[Descargar el instalador para Windows x64](https://github.com/MalverdeX/RustWall/releases/latest)** · [Historial de versiones](https://github.com/MalverdeX/RustWall/releases) · [Reportar un problema](https://github.com/MalverdeX/RustWall/issues)

## Tu primer fondo

1. Descarga **Instalar-RustWall.exe** en Releases. El instalador no está firmado digitalmente. Comprueba su SHA-256 antes de usarlo.
2. Abre RustWall desde Inicio y arrastra tus MP4 a la biblioteca. Se leen desde su ubicación original. No se incluyen videos.
3. Marca los archivos, ordénalos y pulsa **Aplicar fondo**. Cierra el panel cuando quieras.
4. Si quieres que el fondo vuelva al iniciar sesión, activa la opción en **Inicio**.

## Descargas y recortes

Abre **Descargas** y pega el enlace de un video público de YouTube que tengas permiso para descargar. Pulsa **Analizar** y selecciona una de las resoluciones disponibles. Para recortar un video local, usa **Recortar archivo** o selecciona uno en Biblioteca y pulsa **Usar video de Biblioteca**.

**Desde** y **Hasta** admiten segundos, minutos y segundos u horas, minutos y segundos. Por ejemplo, de `02:04` a `02:07.500` se guardan 3,5 segundos. **Completo** restablece el intervalo. La descarga usa búsqueda en la fuente y puede necesitar datos adicionales por el índice y los fotogramas clave. RustWall renueva los enlaces al descargar. Si un fragmento deja de avanzar durante 45 segundos, intenta otra pista compatible con el mismo intervalo. Los videos restringidos o sin formatos disponibles pueden fallar.

RustWall guarda un nuevo MP4 H.264 en la carpeta Descargas/RustWall, con audio AAC opcional. La exportación recodifica el video y puede tardar, especialmente en 4K. El indicador muestra la velocidad de procesamiento y el tiempo restante estimado. El resultado se añade sin marcar a la lista actual. Para usarlo, selecciona el monitor, pulsa **Asignar a pantalla seleccionada** y después **Aplicar fondo**. Para escuchar el audio del fondo, actívalo también en Sonido.

El reproductor de fondos sigue siendo independiente. Las herramientas externas solo hacen falta en Descargas. El botón de instalación usa WinGet para instalar FFmpeg con ffprobe, Deno y yt-dlp. También puedes instalarlos por tu cuenta y añadirlos al PATH. Para actualizar el extractor ejecuta `winget upgrade --id yt-dlp.yt-dlp --exact`. El análisis envía el identificador del video a YouTube y solicita la miniatura. No se usan cookies del navegador.

## Biblioteca compartida

En **Biblioteca**, pulsa **Elegir carpeta** o pega una ruta y pulsa Enter. RustWall busca los MP4 de la carpeta y sus subcarpetas al abrir el panel y detecta cambios mientras está abierto. **Actualizar** repite la búsqueda. También puedes añadir videos individuales.

Para asignar fondos distintos, pulsa el número del monitor junto a cada video y después **Aplicar fondo**. Por ejemplo, pulsa **1** junto al primer video y **2** junto al segundo. La biblioteca es la misma para todas las pantallas. Las casillas permiten elegir varios videos para el monitor seleccionado.

## Varias pantallas

| Modo | Comportamiento |
| --- | --- |
| Duplicar | Una reproducción sincronizada en todas las pantallas, con una sola pista de audio. |
| Por pantalla | Una selección independiente para cada monitor, con su propio encuadre, volumen y transiciones. |
| Copiar principal | Copia los ajustes y la lista al monitor elegido. El audio de la copia empieza silenciado. |

**Original 1:1** centra la imagen sin estirarla. Si las resoluciones no coinciden, puede dejar márgenes o recortar. Usa **Ajustar** para ver todo el cuadro o **Rellenar** para cubrir toda la pantalla. Puedes elegir corte, fundido o paso a negro, y pausar al usar batería o aplicaciones a pantalla completa.

RustWall usa los códecs de Windows. Para mayor compatibilidad se recomienda MP4 H.264 con audio AAC. Cuando cambia la disposición de monitores la reproducción puede reiniciarse. Si cambias un monitor de puerto, Windows puede asignarle otra identidad.

## Instalación manual y desinstalación

Elige **Inicio → Detener fondo**, cierra el panel e instala la nueva versión. Las listas se guardan en `%LOCALAPPDATA%\RustWall`. Para quitar la app, desactiva el inicio automático, detén el fondo, cierra el panel y elimina su acceso de Inicio y su carpeta si ya no necesitas las listas. Los MP4 originales permanecen en su ubicación.

## Actualizaciones desde la aplicación

Desde la versión 1.2.0, usa **Inicio → Buscar actualizaciones**. Si hay una versión más reciente, el botón muestra su número. Elige **Actualizar** para descargarla y reiniciar las aplicaciones que estaban activas. **Más tarde** conserva tu versión actual. Si usas una edición anterior a 1.2.0, instala esta versión manualmente una vez.

Mientras se usa la aplicación, un proceso temporal consulta la última versión estable de GitHub cada 12 horas. La consulta manual se puede hacer en cualquier momento. No se envían listas, archivos personales ni ajustes. El actualizador compara el tamaño y la huella SHA-256 con los metadatos de GitHub antes de abrir el instalador. Esa comprobación depende de la seguridad del repositorio y no sustituye una firma del editor.

## Desarrollo

En Windows x64 con Rust estable, Cargo, herramientas de compilación de Windows y .NET Framework 4.8, ejecuta `.\build.ps1` desde PowerShell. El instalador queda en `dist`. Puedes verificar la instalación temporal con `.\dist\Instalar-RustWall.exe --check`. El motor usa MediaPlayer y Windows Composition. El panel y el instalador se compilan con el compilador de .NET Framework. Consulta [los avisos de terceros](THIRD-PARTY.txt).

También puedes probar [RustDock](https://github.com/MalverdeX/RustDock) para personalizar la barra de tareas.

### Publicar una actualización

1. Incrementa la versión de `Cargo.toml` con tres componentes numéricos. Actualiza `Cargo.lock` y confirma los cambios en Git.
2. Ejecuta `.\build.ps1` y prueba `.\dist\Instalar-RustWall.exe --check`. La compilación asigna la misma versión al actualizador.
3. Crea un borrador de GitHub Release con la etiqueta `vX.Y.Z` correspondiente al commit. Adjunta `Instalar-RustWall.exe` y `SHA256SUMS.txt` desde `dist`. Conserva el nombre exacto del instalador.
4. Publica la release estable como la más reciente. Los commits, borradores y versiones preliminares no activan actualizaciones.
5. Comprueba el archivo público ejecutando `.\dist\Actualizador.exe --verify`. La prueba descarga y verifica el instalador publicado sin ejecutarlo. El código de salida esperado es 0.

## Licencia

El código propio de RustWall se distribuye bajo la [licencia MIT](LICENSE). Puedes usarlo, modificarlo y redistribuirlo conservando el aviso de copyright y el texto de la licencia. Los componentes de terceros conservan sus licencias originales.
