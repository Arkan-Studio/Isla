# Registro de cambios

Todos los cambios relevantes de **Isla by ARKAN** se documentan en este archivo.

## [1.4.4] - 2026-12-21

### Mejoras
- **Solo música y navegadores:** Isla muestra únicamente apps de streaming (Spotify, Apple Music, iTunes, YouTube Music, Amazon Music, TIDAL, Deezer, SoundCloud, Qobuz y Pandora) y navegadores. Los reproductores de archivos locales, como VLC o el Reproductor multimedia de Windows, ya no aparecen.

### Correcciones
- Riot Client, los juegos y otras aplicaciones ya no aparecen como si reprodujeran música, ni en la píldora ni como último reproductor.

## [1.4.3] - 2026-12-19

### Mejoras
- **Reemplazar el volumen de Windows** (Ajustes → Avisos) explica mejor qué hace, y solo aparece si la barra de volumen de Isla está activada.

### Correcciones
- El panel de volumen de Windows 10 vuelve siempre que Isla deja de funcionar, también si se cierra a la fuerza, falla, se actualiza o se desinstala. Antes podía quedar oculto hasta reiniciar.
- Con la barra de volumen de Isla desactivada, ya no se oculta el panel de Windows.

## [1.4.2] - 2026-12-18

### Nuevo
- **Privacidad al instalar:** antes de instalar ves qué servicios externos consulta Isla y puedes desactivar cada uno.
- **Las mismas opciones en Ajustes:** «Buscar letras en internet», «Icono del último sitio» y «Avisar de nuevas versiones». Con la búsqueda de letras desactivada, las que ya tienes guardadas siguen funcionando.

### Mejoras
- Restablecer los ajustes respeta lo que elegiste en privacidad.

## [1.4.1] - 2026-12-18

### Nuevo
- **Comprobar actualizaciones a un clic:** un botón en la cabecera de los ajustes, junto a la X, te dice si ya tienes la última versión o si hay una nueva.
- **Isla se actualiza sin el instalador:** los ajustes se funden a negro, ves el progreso en ese mismo sitio y la ventana se recoge en la píldora al terminar.
- **Bienvenido de nuevo:** tras actualizarse, la píldora te saluda. Púlsala y vuelve a tu música.

### Mejoras
- Si cancelas el permiso de Windows, puedes reintentarlo o abrir Isla como estaba.

## [1.4.0] - 2026-12-18

### Nuevo
- **Actualizaciones en la cabecera:** junto al botón de cerrar ves la versión disponible, el progreso de la descarga y el botón para instalarla. Puedes cerrar los ajustes mientras se descarga; Isla te avisa al terminar.
- **Acerca de:** la versión, los enlaces del proyecto y una forma sencilla de apoyar a ARKAN.

### Mejoras
- **Ajustes reorganizados:** la página Avanzado desaparece y cada opción está junto a lo que controla. Las que dependen de otra solo aparecen cuando hacen falta.
- **Comentarios más simple:** eliges el tipo, escribes y envías. Lo opcional queda aparte.
- Panel más grande y con más espacio entre secciones.
- Los ajustes se cierran con una **X**.

### Correcciones
- Se retiraron los enlaces a Discussions, que no llevaban a ninguna parte.

## [1.3.0] - 2026-12-18

### Mejoras
- **Los ajustes nacen de la píldora:** el panel se despliega desde ella y se recoge en ella al cerrarlo, pulsar Esc o ir a otra ventana. La píldora sigue viva arriba, así que ves al momento los cambios de tamaño, posición y color.
- Panel más amplio, con textos más grandes y los mismos colores y formas que la isla.
- Los ajustes recuerdan la última página y, si dejas un comentario a medio escribir, no se pierde al cerrarlos.

### Correcciones
- En Comentarios, el botón **Discussions** ya no aparece cortado.

## [1.2.0] - 2026-12-18

### Nuevo
- **Guía rápida:** la primera vez, Isla te da la bienvenida y te ofrece aprender sus gestos en menos de un minuto. Puedes saltarla o repetirla desde Ajustes → Sistema.
- **Actualizaciones desde Isla:** te avisa cuando hay una versión nueva, muestra las novedades y la instala por ti. Puedes dejarlo para más tarde u omitir esa versión.
- Botón **Buscar ahora** en Ajustes → Sistema.

### Correcciones
- El mensaje de bienvenida ya no tapa el contenido de la píldora.
- Isla busca versiones nuevas aunque lleve días abierta; antes solo lo hacía al iniciarse.

## [1.1.3] - 2026-12-18

### Mejoras
- **Las letras gastan menos CPU:** solo se repinta la palabra que se está cantando, y en pantallas de 120 Hz o más la letra se anima a unos 50-60 cuadros por segundo.

## [1.1.2] - 2026-12-18

### Cambios
- El instalador se descarga como **Isla Setup**, con un icono compatible con todas las vistas de Windows y los datos del archivo completos.
- Isla se instala ahora en `C:\Program Files\Isla`. Windows pide permiso de administrador solo al pulsar **Instalar** (y al desinstalar); Isla sigue funcionando sin permisos especiales.
- Al actualizar desde 1.1.0 o 1.1.1 se quita la instalación anterior y se conservan tus ajustes.
- El desinstalador espera a que Isla se cierre antes de borrar sus archivos y, si cancelas el permiso, no modifica nada.

## [1.1.1] - 2026-12-18

### Mejoras
- **Descarga mucho más liviana:** `Isla-Setup.exe` pasa de ~200 MB a ~77 MB. El ejecutable va comprimido y se descomprime una sola vez a disco la primera vez que se abre, así que el consumo de RAM no aumenta.
- Isla elimina sola los archivos temporales de versiones anteriores, y el desinstalador también borra esa caché.
- Solo se incluyen los idiomas que usa Isla (español e inglés).

## [1.1.0] - 2026

### Nuevo
- Isla pasa a **código abierto (GPLv3)**. Marcas y recursos de marca protegidos (ver `TRADEMARKS.md`); contribuciones con DCO.
- El feedback de Ajustes y del desinstalador ahora se envía de verdad (canal privado de Discord), con estado de error, «Reintentar» y atajo a GitHub Issues.
- Aviso opcional de **nueva versión** (una consulta al día a GitHub, desactivable en Ajustes → Sistema).
- Enlaces a Issues y Discussions desde Ajustes.
- Descargas automatizadas: `Isla-Setup.exe` y su huella SHA-256 se publican con cada Release.
- Instalador y desinstalador nativos rediseñados con la identidad oficial de **Isla by ARKAN** (píldora interactiva, vitrina de modos en vivo y flujo de despedida con comentarios).
- Módulo de **Comentarios / Feedback** integrado en Ajustes con soporte para categorías, valoración opcional y adjunto transparente de información técnica.
- Estante rápido de archivos con apertura automática al arrastrar hacia el borde superior.
- Letras sincronizadas palabra a palabra y modo de letra lateral junto a la píldora compacta.
- Soporte bilingüe completo en tiempo real (**Español / English**).

### Mejoras
- Optimización de animaciones en 60/120 Hz con `CompositionTarget.Rendering` y transformaciones en GPU.
- Registro local de diagnósticos en `%LOCALAPPDATA%\Isla\isla.log`.
- Avisos fluidos de cambio de salida de audio, volumen, batería y temporizador.
