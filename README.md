# TodAps Lyrics

[![Instalar en Windows](docs/instalar-windows.svg)](https://github.com/luiyeth/TodAps-Lyrics/releases/download/v4.0.0/TodAps-Lyrics-4.0.0-Windows-x64.exe)

**Gratis · Windows 10 y 11 · x64 · 56 MB**<br/>Abre el archivo `.exe` descargado y sigue el asistente. El instalador aún no tiene firma digital, por lo que Windows puede mostrar «Editor desconocido».

Letras sincronizadas para Spotify y otros reproductores en Windows. La app lee la sesión multimedia del equipo y adapta los colores de cada tema a la portada del álbum.

[Probar la demo](https://todaps.com/lyrics/#temas) · [Descargar el instalador y verificar SHA-256](https://github.com/luiyeth/TodAps-Lyrics/releases/latest) · [Guía de uso](docs/GUIA.md)

![TodAps Lyrics con un vinilo y la carátula de la demo](docs/lyrics.jpg)

## Para escuchar

1. Instala TodAps Lyrics en Windows 10 (2004 o posterior) o Windows 11 de 64 bits.
2. Reproduce música en la misma PC, en Spotify, el navegador, jw.org, JW Library u otro reproductor. La app lo detecta sola.
3. Pulsa **T** para cambiar de tema y **F** para activar la pantalla completa. También puedes abrir audio y letras LRC desde tu equipo.

Elige Cristal, Cosmo, Vinilo, Cartel, Túnel, Cine, Neón, Aurora, Lluvia, Mercurio o Caleidoscopio. Si no hay letra sincronizada, se muestran la carátula y los datos de la canción.

## Novedades de la 4.0

- Detecta sola de dónde viene la música: Spotify, Apple Music, TIDAL, VLC, YouTube en el navegador y cualquier reproductor que informe a Windows. Si suenan varios, sigue la música que empezó después.
- Compatible con jw.org y con JW Library: reconoce el cántico, muestra su portada y usa los tiempos oficiales de cada verso cuando existen.
- Mercurio es nuevo: pliegues anchos de metal que fluyen sin temblar.
- Cartel mueve su degradado con claridad y avanza con cada golpe de la música.
- La ventana flotante muestra el tema elegido, con su fondo, su tipografía y su movimiento.
- Reconoce todas las voces del DJ de Spotify, entre ellas Nico y Fabi.
- Encuentra más letras. Si tu edición no tiene letra exacta, usa la más cercana y lo avisa.
- Portadas en alta definición, también en Cine y en otros reproductores.
- Se quitó Mezcla. La app mantiene el tema que elijas.

## Novedades de la 3.3.0

- Animación mucho más fluida, hasta la frecuencia de actualización de la pantalla, y fondos más nítidos en televisores 4K.
- Cosmo, Túnel, Vinilo, Cartel, Cine y Cristal estrenan fondos que se mueven con la música.
- Cambios entre canciones sin cortes.
- Botón «Con letra / Sin letra» siempre a la vista en la barra superior, también con la tecla **V**.
- Escena especial en azul cuando habla el DJ de Spotify.
- Se quitó el tema Polvo.

## Compilar en Windows

Necesitas el SDK de .NET 10 y Microsoft Edge WebView2. Desde la raíz del repositorio, ejecuta en PowerShell

```powershell
dotnet publish TodapsMusic.csproj -c Release -r win-x64 -o dist
.\dist\TodapsLyrics.exe
```

Para ejecutar las pruebas, publicar y generar el instalador con Inno Setup 7 en un solo paso, usa `./setup/Build-Release.ps1`. Con `-Thumbprint` firma el programa y el instalador con un certificado del almacén de Windows. El asistente se genera en `instalador/`. La descarga de WebView2 se verifica con la firma de Microsoft y queda fuera de Git.

## Desarrollo

- `Program.cs` inicia la app y `Player*.cs` conecta las sesiones multimedia de Windows con la interfaz, la ventana y la bandeja.
- `TodapsMusic.html` contiene los temas, el reproductor, la demo instrumental y los textos en español e inglés. Utiliza el puente nativo de la app.
- `LrclibProvider.cs`, `TrackMatch.cs`, `Fallback.cs` y los analizadores LRC resuelven las letras y sus tiempos. `SongStore.cs` las guarda.
- `tests/` contiene las pruebas del motor. No usan internet: `dotnet test tests/Tests.csproj`.
- `PlaybackMeter.cs` obtiene el nivel de audio para animar el logo.

Para probar la integración, ejecuta `TodapsLyrics.exe --test` desde una carpeta nueva. La prueba abre la ventana real con un perfil aparte, consulta servicios externos y escribe `result.txt` y capturas en esa carpeta. Revisa los archivos antes de compartirlos.

## Privacidad

La búsqueda automática usa metadatos de la canción para consultar LRCLIB y, de forma opcional, KuGou. Para mejorar la portada se consulta el catálogo de Apple. La traducción es opcional y envía el texto de la letra a MyMemory. Una vez al día se consulta GitHub para avisar de versiones nuevas, y se puede desactivar. El medidor, las letras guardadas y el registro de errores permanecen en el equipo. La app no solicita contraseñas de Spotify ni envía audio. Consulta la [guía](docs/GUIA.md) para conocer los datos enviados y las limitaciones de sincronización.

## Licencia

El código original se distribuye bajo la [licencia MIT](LICENSE). La marca TodAps, el logotipo y las imágenes promocionales quedan fuera de esa licencia. Las letras y portadas consultadas pertenecen a sus respectivos titulares.

Se conservan los avisos de [LyricsOverlay](LICENSE-LyricsOverlay.txt), [NAudio](LICENSE-NAudio.txt), [.NET y WebView2](setup/notices/). TodAps Lyrics es una aplicación independiente de Spotify y de Watch Tower.
