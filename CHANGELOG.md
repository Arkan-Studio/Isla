# Registro de cambios

Todos los cambios relevantes de **Isla by ARKAN** se documentan en este archivo.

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
