# TodAps Lyrics

[![Instalar en Windows](docs/instalar-windows.svg)](https://github.com/luiyeth/TodAps-Lyrics/releases/download/v3.1.0/TodAps-Lyrics-3.1.0-Windows-x64.exe)

**Gratis · Windows 10 y 11 · x64 · 56 MB**<br/>Abre el archivo `.exe` descargado y sigue el asistente. El instalador aún no tiene firma digital, por lo que Windows puede mostrar «Editor desconocido».

Letras sincronizadas para Spotify y otros reproductores en Windows. La app lee la sesión multimedia del equipo y adapta los colores de cada tema a la portada del álbum.

[Probar la demo](https://todaps.com/lyrics/#temas) · [Descargar el instalador y verificar SHA-256](https://github.com/luiyeth/TodAps-Lyrics/releases/latest) · [Guía de uso](docs/GUIA.md)

![TodAps Lyrics con un vinilo y la carátula de la demo](docs/lyrics.jpg)

## Para escuchar

1. Instala TodAps Lyrics en Windows 10 (2004 o posterior) o Windows 11 de 64 bits.
2. Reproduce una canción en Spotify en la misma PC. Para usar el navegador, selecciona **Windows · Auto**.
3. Pulsa **T** para cambiar de tema y **F** para activar la pantalla completa. También puedes abrir audio y letras LRC desde tu equipo.

Elige Cristal, Cosmo, Vinilo, Cartel, Túnel o Cine. Mezcla alterna entre los seis estilos. Si no hay letra sincronizada, se muestran la carátula y los datos de la canción.

## Compilar en Windows

Necesitas el SDK de .NET 10 y Microsoft Edge WebView2. Desde la raíz del repositorio, ejecuta en PowerShell

```powershell
dotnet publish TodapsMusic.csproj -c Release -r win-x64 -o dist
.\dist\TodapsLyrics.exe
```

Para generar el instalador con Inno Setup 7, ejecuta `./setup/Prepare-WebView2.ps1` y compila `setup/Todaps.iss`. El asistente se genera en `instalador/`. La descarga de WebView2 se verifica con la firma de Microsoft y queda fuera de Git.

## Desarrollo

- `Program.cs` conecta las sesiones multimedia de Windows con la interfaz WebView2.
- `TodapsMusic.html` contiene los temas, el reproductor y la demo instrumental. Utiliza el puente nativo de la app.
- `LrclibProvider.cs`, `Fallback.cs` y los analizadores LRC resuelven las letras y sus tiempos.
- `PlaybackMeter.cs` obtiene el nivel de audio para animar el logo.

Para probar la integración, ejecuta `..\dist\TodapsLyrics.exe --test` desde una carpeta nueva situada dentro del proyecto. La prueba consulta servicios externos y escribe capturas e información sobre la sesión multimedia activa en esa carpeta. Revisa los archivos antes de compartirlos.

## Privacidad

La búsqueda automática usa metadatos de la canción para consultar LRCLIB y, de forma opcional, KuGou. Para mejorar la portada de Spotify se consulta el catálogo de Apple. El medidor funciona localmente. La app no solicita contraseñas de Spotify ni envía audio. Consulta la [guía](docs/GUIA.md) para conocer los datos enviados y las limitaciones de sincronización.

## Licencia

El código original se distribuye bajo la [licencia MIT](LICENSE). La marca TodAps, el logotipo y las imágenes promocionales quedan fuera de esa licencia. Las letras y portadas consultadas pertenecen a sus respectivos titulares.

Se conservan los avisos de [LyricsOverlay](LICENSE-LyricsOverlay.txt), [NAudio](LICENSE-NAudio.txt), [.NET y WebView2](setup/notices/). TodAps Lyrics es una aplicación independiente de Spotify.
