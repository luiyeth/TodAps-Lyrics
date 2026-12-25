# TodAps Lyrics 4.0.0 para Windows

Las siete barras del logo dentro de la app siguen los picos de volumen. En Windows, [NAudio](https://github.com/naudio/NAudio) lee el nivel de la sesión de Spotify. Para otros reproductores del modo automático se usa la salida multimedia predeterminada, que puede incluir sonidos de otras apps. Los archivos locales y la demo se analizan dentro de WebView2. No se usa el micrófono ni se guarda o envía audio. El logo vuelve a su forma original al pausar. El icono de Windows es estático.

Abre **TodAps-Lyrics-4.0.0-Windows-x64.exe** en Windows 10 (compilación 19041 o superior) o Windows 11 de 64 bits. El asistente instala la aplicación en tu perfil y agrega un acceso en Inicio. El acceso del escritorio es opcional. Si falta WebView2 se necesita internet. Para actualizar, cierra la aplicación y vuelve a ejecutar el asistente. Para quitarla, usa Aplicaciones instaladas en Windows. La desinstalación conserva la caché y los ajustes en tu perfil. La aplicación incluye .NET y utiliza el motor WebView2 de Windows. No modifica Spotify, no agrega servicios y conserva las preferencias de TodAps Music. Sus ajustes se guardan en %LOCALAPPDATA%\TodapsMusicLyrics.

## Temas de letras

La primera vez se abre **Cosmo**. Si ya usabas la aplicación, se conserva tu tema guardado.

En la barra superior, elige **Con letra** (inicial) o **Sin letra**. También puedes cambiarlo en **Temas** o con la tecla **V**. Esta preferencia se guarda para todos los temas. Sin letra muestra la portada, el título y el artista, incluso si hay una letra disponible. En la ventana flotante se ve el título.

Pulsa **Temas** en la parte superior o usa **T** para cambiar sin interrumpir la música. El tema elegido se guarda al cerrar la app. Para ver una prueba sin Spotify, abre **Temas** y elige **Probar con la demo**. La demo reproduce su propio audio y no detiene los demás reproductores.

- **Cristal** usa únicamente la tipografía Pulso, con portada grande y versos que se desplazan suavemente.
- **Cartel** usa un degradado con los tonos de la portada que se desplaza todo el tiempo y avanza con cada golpe de la música. Intensifica los tonos y ajusta la luminosidad para mantener el contraste. Divide los versos largos en frases cortas y comparte con Cosmo y Túnel 144 iconos blancos. El diccionario local reconoce 2121 palabras y 784 expresiones en español e inglés. Se buscan las frases antes de dividir el verso. Por ejemplo, «me rompiste el corazón» activa un corazón partido y «otro atardecer» muestra el sol en el horizonte. En inglés, las contracciones con apóstrofo recto o curvo se interpretan igual. Si falta una coincidencia, se añade un símbolo neutro. Cada palabra pasa a blanco puro al comenzar a cantarse y sigue blanca hasta que cambia la frase en pantalla. Esto también se aplica a nombres de colores como «azul» y «rojo».
- **Túnel** acerca las palabras sobre un fondo que mezcla suavemente los colores de la portada. Las líneas de luz salen hacia los bordes al ritmo de la canción. El centro se oscurece para que destaque la palabra activa. Aparece un solo icono a la vez, con al menos 1,25 segundos y tres palabras intermedias entre apariciones.
- **Vinilo** muestra la portada en el 88 % del diámetro del disco y deja un borde de surcos. El brazo avanza desde el borde hacia el centro según la posición de reproducción y se levanta al cambiar de disco. Al pausar, la aguja se aparta del disco.
- **Cosmo** simula un viaje por un campo de estrellas y nebulosas con los colores de la carátula. Las letras y los iconos permanecen blancos incluso en el fondo. Las frases con iconos se acercan, pasan a los lados y se desvanecen. La velocidad se ajusta a la cadencia de la letra y a los picos del audio. Cuando muchas palabras llegan seguidas se agrupan y cada una se ilumina en su momento.
- **Cine** amplía la portada en alta definición, la desplaza suavemente y sitúa la letra en la zona inferior.
- **Neón** enciende cada palabra como un rótulo al cantarla. Su luz tiñe los ladrillos y se refleja en el suelo mojado.
- **Aurora** mueve luces del norte con los colores de la portada y refleja los versos en un lago.
- **Lluvia** muestra la portada tras un cristal con gotas que la refractan. Las palabras se enfocan al cantarse.
- **Mercurio** es metal pulido en pliegues anchos que fluyen sin cortes. Cada golpe levanta una ola desde la palabra que se canta.
- **Caleidoscopio** multiplica la portada en espejos que giran con la música.
- Estos cinco temas necesitan WebGL 2. Si el equipo no lo ofrece, se muestra la letra sobre un fondo con los colores de la portada.

Durante la introducción se mantiene el tema seleccionado y aparece el título con el artista. Al cambiar de pista, la portada anterior se mantiene hasta recibir la nueva o hasta que vence la espera. Los colores se mezclan durante 1,38 segundos y la portada de alta resolución aparece sin reiniciar el color. Cosmo mantiene la forma de la nebulosa mientras cambia su iluminación. Si el equipo tiene activo el modo de movimiento reducido se omite la transición animada.

Las animaciones se guían por los tiempos de la letra. Mientras no haya letra, el tema sigue activo y presenta los datos de la canción con barras animadas decorativas. No representan un análisis de la señal de audio. En cuanto llega el primer verso, la información se desvanece para dar paso al texto. Los movimientos de fondo y tipografía se suavizan durante la reproducción y se detienen al pausar. En la ventana flotante se mantiene una sola línea para facilitar la lectura. Con la letra activada, pulsa **L** para volver a Cristal en modo de solo letras. Los colores de portada se mantienen en los nuevos temas, con ajustes de contraste para que se lean bien.

El icono adapta la [marca oficial TodAps](https://todaps.com/assets/home/todaps-logo-128.png) con siete barras de ecualizador en triángulo. Cartel y Túnel se inspiran en [esta referencia visual](https://www.instagram.com/reel/Dg0ipBLMO42/).

## Cómo usarlo

- **F** o doble clic en el área de visualización abre o cierra la pantalla completa. Los controles se ocultan tras unos 1,15 segundos de inactividad. Mueve el ratón para recuperarlos.
- **L** alterna entre portada con versos y solo letras. Pulsa **Esc** para salir de pantalla completa o de la ventana flotante. La ventana flotante se mueve arrastrando desde el centro.
- Usa la barra espaciadora para reproducir o pausar. Haz clic sobre otro verso para ir a él, o usa las flechas izquierda y derecha. Estos controles dependen de lo que admita el reproductor.
- El selector superior permite elegir la detección automática, solo Spotify de escritorio o archivos locales. La música debe reproducirse en esta computadora y el navegador debe publicar los datos multimedia.
- En **Abrir** puedes cargar audio y letras LRC, sustituir las letras de la canción en curso o activar la demo. En Personalizar puedes ajustar tamaño, luz, partículas, velocidad y desfase. Se conservan la fuente remota elegida, la búsqueda opcional y la sincronización. El botón de restablecer solo modifica los ajustes visuales y el desfase. El desfase positivo retrasa la letra. Los archivos LRC admiten tiempos por palabra, desfase interno y codificación antigua de Windows.
- Todos los temas ajustan automáticamente el color y el contraste a la portada. En **Personalizar** puedes consultar la resolución y la fuente de la imagen. Para archivos MP3 y FLAC se buscan imágenes JPEG o PNG en los primeros 16 MB de metadatos. Si no se encuentra una portada se usa la ilustración local.

## Letras a tu manera

- **¿Letra incorrecta?** Pulsa el botón de la lupa en la barra inferior o el crédito para ver otras versiones, buscar por título, artista o verso, abrir un LRC u ocultar la letra en esa canción. La elección se recuerda.
- **Ajuste por canción.** Las teclas **+** y **−** retrasan o adelantan la letra 0,1 segundos solo en la canción actual. El ajuste general se suma a todas.
- **Traducción.** Se muestra bajo cada verso en el idioma de la interfaz. Envía el texto a [MyMemory](https://mymemory.translated.net/doc/spec.php), que permite unos 5000 caracteres gratuitos al día. Las traducciones obtenidas se guardan.
- **Ventana flotante.** Arrástrala desde el centro y cambia su tamaño desde los bordes. Recuerda posición, tamaño y opacidad.
- **Bandeja y atajos.** Son opcionales. Ctrl+Alt+O muestra u oculta la app, Ctrl+Alt+L abre las letras flotantes y Ctrl+Alt+T cambia de tema.
- **Ahorro de energía.** Con batería reduce los fotogramas, las partículas y los efectos de cristal. Puedes activarlo siempre o nunca.
- **Si algo falla.** La vista se recupera sola si se cierra su proceso. En Personalizar puedes abrir el registro de errores, que no contiene letras y no se envía. El único título y artista que anota es el de los segmentos hablados del DJ de Spotify.

## Reproductores compatibles

En **Automático** la app sigue al reproductor que está sonando. Funciona con los que informan a Windows de lo que reproducen, como Spotify, Apple Music, TIDAL, VLC, Media Player o un navegador. Si suenan dos, muestra la música que empezó después. Un clip corto del navegador no reemplaza a una canción. **Solo Spotify** ignora los demás.

**jw.org y JW Library.** JW Library no informa del título ni de la portada, solo de la duración. La app la compara con el catálogo público de jw.org, que tiene la duración exacta de cada grabación, y así reconoce la canción. El texto, los tiempos y la portada se leen de jw.org cuando suena y no vienen incluidos en la app. No se consulta ningún archivo de JW Library. Las canciones sin tiempos publicados se muestran sin letra. TodAps Lyrics no está afiliada a Watch Tower. El contenido pertenece a sus titulares y se usa según las [condiciones de jw.org](https://www.jw.org/es/terminos-y-condiciones-uso/).

## Datos y cobertura

TodAps consulta artista y título de la canción en el [catálogo de Apple](https://developer.apple.com/library/archive/documentation/AudioVideo/Conceptual/iTuneSearchAPI/UnderstandingSearchResults.html). Busca una portada de hasta 3000 × 3000 píxeles y compara la imagen en el equipo con la miniatura de Windows. Si la candidata es diferente, es más pequeña o el servicio no responde, conserva la imagen original. La resolución indica el tamaño de la imagen recibida. El detalle también depende del archivo que publicó el sello.

La sesión multimedia de Windows proporciona la posición, el título, el artista, el álbum y la portada cuando están disponibles. Para buscar letras se envían título, artista, álbum y duración a [LRCLIB](https://lrclib.net/). Puedes habilitar KuGou en Personalizar como segunda búsqueda por título, artista y duración. No se piden credenciales de Spotify. La disponibilidad y sincronización dependen de la grabación y del catálogo. Si tu edición no tiene letra, se usa la de la edición más cercana, con hasta 32 segundos de diferencia, y se puede ajustar con + y −. Si solo existe el texto, se reparte a lo largo de la canción. En ambos casos la app lo indica. Si solo hay tiempos de línea, los tiempos de palabra se estiman. Las letras encontradas se guardan en %LOCALAPPDATA%\TodapsMusicLyrics\songs. Se conservan hasta 800 canciones y siempre las que hayas ajustado. En los remixes se comprueban título, créditos y duración. Si faltan créditos de la remezcla en el catálogo, es posible que no haya letra disponible.

## Investigación de diseño

| Referencia | Técnica estudiada y aplicación |
|---|---|
| [Apple · Materials](https://developer.apple.com/design/human-interface-guidelines/materials) | Separar los controles flotantes del contenido. Las letras conservan contraste sobre el fondo. |
| [rdev · shader-utils.ts](https://github.com/rdev/liquid-glass-react/blob/master/src/shader-utils.ts) | Mapas de desplazamiento. Se genera un mapa de dos canales por control, recalculado al redimensionar. |
| [ptu14 · shaders.ts](https://github.com/ptu14/liquid-glass/blob/HEAD/packages/core/src/shaders.ts) | Normales y refracción en el borde. Todaps calcula la distancia al contorno de una cápsula y la desviación de la luz con índice 1.5. |
| [dpawlikowski · liquid-glass.css](https://github.com/dpawlikowski/liquid-glass/blob/HEAD/src/core/liquid-glass.css) | Combinación de filtros SVG, desenfoque y reflejos. Los controles siguen siendo HTML. El resultado depende de la aceleración gráfica y de WebView2. |
| [AMLL · mesh renderer](https://github.com/amll-dev/applemusic-like-lyrics/blob/HEAD/packages/core/src/bg-render/mesh-renderer/index.ts) | Fondo animado a partir de la portada. Aquí se utiliza un lienzo pequeño con gradientes en movimiento, separado del texto. |
| [bilalgursen · liquid-glass](https://github.com/bilalgursen/liquid-glass) | Respuesta al puntero y movimiento elástico. En Todaps los reflejos siguen la posición horizontal del puntero y los controles se comprimen al pulsarlos. |

El efecto visual es una implementación para Windows inspirada en Liquid Glass. La interfaz no utiliza el framework de Apple. El análisis de LRC y el proveedor de LRCLIB adaptan código de [LyricsOverlay](https://github.com/sidpi/LyricsOverlay/tree/v1.1.5), con licencia MIT incluida.

## Compilación

Con el SDK de .NET 10 para Windows, ejecuta `dotnet publish TodapsMusic.csproj -c Release -r win-x64 -o dist` en la carpeta del código fuente. El HTML usa el puente nativo del ejecutable. El argumento de desarrollo `--test` genera capturas y un informe en la carpeta de trabajo, consulta las fuentes de letras y cierra la instancia de prueba.
Para generar el instalador ejecuta `setup\Build-Release.ps1`. Prueba, publica, firma si indicas un certificado y deja el archivo en la carpeta instalador junto a su SHA-256.
