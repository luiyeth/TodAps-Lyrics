# TodAps Lyrics

[![Instalar en Windows](docs/instalar-windows.svg)](https://github.com/luiyeth/TodAps-Lyrics/releases/download/v3.2.0/TodAps-Lyrics-3.2.0-Windows-x64.exe)

**Gratis · Windows 10 y 11 · x64 · 56 MB**<br/>Abre el archivo `.exe` descargado y sigue el asistente. El instalador aún no tiene firma digital, por lo que Windows puede mostrar «Editor desconocido».

Letras sincronizadas para Spotify y otros reproductores en Windows. La app lee la sesión multimedia del equipo y adapta los colores de cada tema a la portada del álbum.

[Probar la demo](https://todaps.com/lyrics/#temas) · [Descargar el instalador y verificar SHA-256](https://github.com/luiyeth/TodAps-Lyrics/releases/latest) · [Guía de uso](docs/GUIA.md)

![TodAps Lyrics con un vinilo y la carátula de la demo](docs/lyrics.jpg)

## Para escuchar

1. Instala TodAps Lyrics en Windows 10 (2004 o posterior) o Windows 11 de 64 bits.
2. Reproduce una canción en Spotify en la misma PC. Para usar el navegador, selecciona **Windows · Auto**.
3. Pulsa **T** para cambiar de tema y **F** para activar la pantalla completa. También puedes abrir audio y letras LRC desde tu equipo.

Elige Cristal, Cosmo, Vinilo, Cartel, Túnel, Cine, Polvo, Neón, Aurora, Lluvia, Mercurio o Caleidoscopio. Mezcla alterna entre los doce estilos. Si no hay letra sincronizada, se muestran la carátula y los datos de la canción.

## Novedades de la 3.2.0

- Seis temas nuevos dibujados por la tarjeta gráfica: Polvo, Neón, Aurora, Lluvia, Mercurio y Caleidoscopio. La letra ilumina, refleja o deforma cada escena.
- Letras más precisas: se comprueban título, artista y duración, se prefieren los tiempos reales por palabra y se reintenta cuando falla el servicio.
- Las letras se guardan en el equipo y aparecen al instante, también sin conexión.
- Botón para elegir otra versión de la letra y ajuste de sincronización por canción (teclas **+** y **−**).
- Traducción opcional de la letra, interfaz en español e inglés y modo de ahorro de energía.
- Ventana flotante que recuerda posición, tamaño y opacidad. Bandeja y atajos globales opcionales.
- Aviso de versiones nuevas, recuperación automática y registro local de errores.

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

La búsqueda automática usa metadatos de la canción para consultar LRCLIB y, de forma opcional, KuGou. Para mejorar la portada de Spotify se consulta el catálogo de Apple. La traducción es opcional y envía el texto de la letra a MyMemory. Una vez al día se consulta GitHub para avisar de versiones nuevas, y se puede desactivar. El medidor, las letras guardadas y el registro de errores permanecen en el equipo. La app no solicita contraseñas de Spotify ni envía audio. Consulta la [guía](docs/GUIA.md) para conocer los datos enviados y las limitaciones de sincronización.

## Licencia

El código original se distribuye bajo la [licencia MIT](LICENSE). La marca TodAps, el logotipo y las imágenes promocionales quedan fuera de esa licencia. Las letras y portadas consultadas pertenecen a sus respectivos titulares.

Se conservan los avisos de [LyricsOverlay](LICENSE-LyricsOverlay.txt), [NAudio](LICENSE-NAudio.txt), [.NET y WebView2](setup/notices/). TodAps Lyrics es una aplicación independiente de Spotify.
