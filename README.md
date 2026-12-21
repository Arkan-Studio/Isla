<p align="center">
  <img src="./Isla/Isla.png" alt="Isla by ARKAN" width="84" />
</p>

<h1 align="center">Isla</h1>

<p align="center">
  <strong>Tu centro de control flotante en el borde superior de Windows.</strong><br/>
  Música, letras sincronizadas palabra a palabra, estante rápido de archivos, salidas de audio y reloj en una píldora nativa, ligera y sin ruido.
</p>

<p align="center">
  <a href="https://github.com/Arkan-Studio/Isla/releases"><img src="https://img.shields.io/badge/Versi%C3%B3n-1.4.4-0A84FF?style=flat-square" alt="Versión 1.4.4" /></a>
  <img src="https://img.shields.io/badge/Plataforma-Windows%2010%20%2F%2011%20(x64)-1E1E22?style=flat-square" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/.NET-10%20WPF-1E1E22?style=flat-square" alt=".NET 10 WPF" />
  <a href="./LICENSE"><img src="https://img.shields.io/badge/Licencia-GPLv3-0A84FF?style=flat-square" alt="Licencia GPLv3" /></a>
  <img src="https://img.shields.io/badge/Telemetr%C3%ADa-0%25-30D158?style=flat-square" alt="0% Telemetría" />
</p>

---

> **English:** Isla is a free, open-source (GPLv3) floating control center for Windows 10/11: music controls, synced lyrics, a quick file shelf, audio output switching and a timer, in a small pill at the top edge of the screen. The app is available in Spanish and English. See the [code signing policy](#code-signing-policy) and the [privacy policy](https://arkan-web.pages.dev/privacidad/).

## Qué hace Isla

Isla vive discretamente en el borde superior de tu pantalla y se expande solo cuando la necesitas:

- **Música y letras sincronizadas** — Compatible con las apps de escritorio de Spotify, Apple Music, iTunes, YouTube Music, Amazon Music, TIDAL, Deezer, SoundCloud, Qobuz y Pandora, y con los principales navegadores. Los juegos y las demás aplicaciones se ignoran. Incluye seguimiento de letra en vivo **palabra a palabra**, vista lateral de letras, ajuste fino de sincronización y caché local de letras.
- **Estante rápido de archivos** — Arrastra cualquier archivo al borde superior para guardarlo temporalmente y sacarlo después hacia otra ventana o aplicación.
- **Audio y micrófono al instante** — Cambia de salida de audio, silencia el micrófono y recibe avisos fluidos al conectar auriculares o ajustar el volumen del sistema.
- **Volumen en la píldora** — En Windows 10, Isla reemplaza el panel de volumen de Windows por su propia barra. Es opcional (Ajustes → Avisos) y el panel original vuelve al cerrar Isla.
- **Temporizador, cronómetro y utilidades** — Reloj integrado, recorte rápido de pantalla y modo *No suspender* sin abrir ventanas extra.
- **Ligero, nativo y privado** — Construido en C# / WPF sobre .NET 10, sin Electron, sin anuncios, sin telemetría oculta y con código abierto (GPLv3).
- **Bilingüe (Español / English)** — Cambia el idioma de toda la interfaz en tiempo real desde Ajustes.

---

## Instalación

1. Descarga [**Isla Setup**](https://arkan-web.pages.dev/descargar/isla) (última versión en [GitHub Releases](https://github.com/Arkan-Studio/Isla/releases)).
2. Ejecuta **Isla Setup** y sigue el asistente.
3. Isla se inicia lista en el borde superior de tu monitor.

### Windows SmartScreen y verificación
Isla aún no está firmada digitalmente, así que Windows puede mostrar «Editor desconocido». Haz clic en **Más información → Ejecutar de todas formas**. Desde 2024 ni siquiera un certificado EV evita el aviso de inmediato: la reputación se construye con las descargas.

En Windows 11, el **Control inteligente de aplicaciones** puede bloquear Isla sin ofrecer esa opción. [Qué puedes hacer](https://arkan-web.pages.dev/isla/instalar/#control-inteligente).

Para verificar la descarga, compara la huella SHA-256 con la del archivo `IslaSetup.exe.sha256` de la Release:

```powershell
Get-FileHash ".\Isla Setup.exe" -Algorithm SHA256
```

También puedes subir el archivo a [VirusTotal](https://www.virustotal.com).

### Requisitos del sistema
- **Sistema operativo:** Windows 10 (19041+) o Windows 11 de 64 bits.
- **Dependencias:** ninguna en el instalador autocontenido.

---

## Atajos globales de teclado

Puedes activarlos o desactivarlos en **Ajustes → Interacción**:

| Atajo | Acción |
| :--- | :--- |
| `Ctrl + Alt + I` | Mostrar / expandir Isla |
| `Ctrl + Alt + M` | Silenciar / activar micrófono |
| `Ctrl + Alt + L` | Abrir / cerrar vista de letras |
| Rueda del ratón sobre Isla | Subir o bajar volumen del sistema |

---

## Privacidad

Isla está diseñada bajo una regla simple: **tus datos son tuyos**.

- **0 % telemetría en segundo plano:** no rastreamos sesiones, canciones escuchadas ni archivos del estante.
- **Tú eliges al instalar:** el instalador muestra estas consultas externas y te deja desactivar cada una.
- **Letras en caché local:** las letras guardadas se almacenan únicamente en tu equipo y puedes borrarlas cuando quieras desde Ajustes.
- **Letras sincronizadas:** al abrir la letra, Isla consulta [lrclib.net](https://lrclib.net) con el título, el artista, el álbum y la duración de la canción. Con YouTube también lo hace para reconocer la canción. Puedes desactivarlo en **Ajustes**.
- **Icono del último sitio:** si escuchaste música en una web conocida, Isla pide su icono al servicio de iconos de Google o a esa misma web. Solo se envía la dirección de portada del sitio, no la página que estabas viendo. Puedes desactivarlo en **Ajustes**.
- **Comentarios voluntarios:** si decides enviarnos un reporte o sugerencia desde Ajustes o el desinstalador, se envía solo lo que ves en pantalla (y los datos técnicos únicamente si tú los marcas). Llega a un **canal privado de Discord** de Arkan Studio a través de `https://arkan-web.pages.dev/api/feedback`.
- **Actualizaciones (opcional):** como máximo una vez al día, o cuando pulsas «Buscar ahora», Isla consulta la última versión publicada en GitHub (`releases/latest`). Si decides actualizar, descarga el instalador de esa Release y comprueba su SHA-256 antes de abrirlo. No envía datos personales y puedes desactivar el aviso en **Ajustes → Sistema**.

Política completa: [arkan-web.pages.dev/privacidad](https://arkan-web.pages.dev/privacidad/).

---

## Code signing policy

**Status:** Isla releases are **not signed yet**. This policy applies to signed releases once the project is accepted by SignPath Foundation.

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

- **Committers and reviewers:** [Arkan Studio maintainers](https://github.com/orgs/Arkan-Studio/people)
- **Approvers:** [Arkan Studio owners](https://github.com/orgs/Arkan-Studio/people?query=role%3Aowner)
- **Builds:** release files are built from this repository by [GitHub Actions](./.github/workflows/release.yml). Every signing request needs manual approval.
- **Contributions:** changes from people outside the team are reviewed by a maintainer before they are merged.
- **Privacy policy:** [arkan-web.pages.dev/privacidad](https://arkan-web.pages.dev/privacidad/) lists every service Isla contacts, including third-party ones ([LRCLIB](https://lrclib.net), Google's favicon service and GitHub).

*En español: las versiones de Isla todavía no están firmadas. Esta política se aplicará a las versiones firmadas cuando SignPath Foundation acepte el proyecto.*

---

## Compilar desde el código fuente

Requiere [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) en Windows:

```powershell
git clone https://github.com/Arkan-Studio/Isla.git
cd Isla
dotnet build Isla/Isla.csproj -c Release
```

Para ejecutarla directamente en modo desarrollo:

```powershell
dotnet run --project Isla/Isla.csproj -c Release
```

---

## Estructura del proyecto

```text
Isla/
├── Isla/                  # Aplicación WPF (.NET 10), instalador, desinstalador y ajustes
│   ├── DesignTokens.xaml  # Paleta oficial, tipografía Geist e iconos vectoriales
│   ├── Strings.es.xaml    # Localización en español
│   ├── Strings.en.xaml    # Localización en inglés
│   ├── InstallerWindow.*  # Asistente de instalación y desinstalación
│   └── SettingsWindow.*   # Panel de ajustes y módulo de comentarios
├── Brand/                 # Manual de marca y assets oficiales de ARKAN
├── CONTRIBUTING.md        # Guía para contribuir
├── SECURITY.md            # Política de seguridad
├── LICENSE                # GNU GPLv3
├── NOTICE                 # Copyright y componentes de terceros
└── TRADEMARKS.md          # Marcas y recursos de marca (no cubiertos por la GPL)
```

---

## Contribuir y soporte

- **¿Encontraste un error?** Abre un [Reporte de error](https://github.com/Arkan-Studio/Isla/issues/new?template=bug_report.yml) en [Issues](https://github.com/Arkan-Studio/Isla/issues).
- **¿Tienes una idea o una pregunta?** Compártela en [Issues](https://github.com/Arkan-Studio/Isla/issues).
- **¿Prefieres escribir desde la app?** Ajustes → Comentarios.
- **¿Quieres contribuir con código?** Consulta [CONTRIBUTING.md](./CONTRIBUTING.md) y el sistema de diseño en [Brand/DESIGN_SYSTEM.md](./Brand/DESIGN_SYSTEM.md).
- **Contacto directo:** `contacto.arkanstudio@gmail.com`

---

## Licencia

Isla es **código abierto bajo GPLv3** (ver [LICENSE](./LICENSE)). Copyright y componentes de terceros (NAudio.Wasapi — MIT, Geist — SIL OFL 1.1) en [NOTICE](./NOTICE). Los nombres «Isla», «ARKAN», «Arkan Studio» y los recursos de `Brand/` no están cubiertos por la GPL: ver [TRADEMARKS.md](./TRADEMARKS.md).

---

<p align="center">
  Hecho con cuidado por <strong><a href="https://github.com/Arkan-Studio">Arkan Studio</a></strong> · <a href="./LICENSE">Código abierto (GPLv3)</a> · <a href="./TRADEMARKS.md">Marcas</a>
</p>
