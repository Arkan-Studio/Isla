<p align="center">
  <img src="./Isla/Isla.png" alt="Isla by ARKAN" width="84" />
</p>

<h1 align="center">Isla</h1>

<p align="center">
  <strong>Tu centro de control flotante en el borde superior de Windows.</strong><br/>
  Música, letras sincronizadas palabra a palabra, estante rápido de archivos, salidas de audio y reloj en una píldora nativa, ligera y sin ruido.
</p>

<p align="center">
  <a href="https://github.com/Arkan-Studio/Isla/releases"><img src="https://img.shields.io/badge/Versi%C3%B3n-1.1.0-0A84FF?style=flat-square" alt="Versión 1.1.0" /></a>
  <img src="https://img.shields.io/badge/Plataforma-Windows%2010%20%2F%2011%20(x64)-1E1E22?style=flat-square" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/.NET-10%20WPF-1E1E22?style=flat-square" alt=".NET 10 WPF" />
  <a href="./LICENSE"><img src="https://img.shields.io/badge/Licencia-C%C3%B3digo%20Disponible-0A84FF?style=flat-square" alt="Licencia de Código Disponible (Uso Personal)" /></a>
  <img src="https://img.shields.io/badge/Telemetr%C3%ADa-0%25-30D158?style=flat-square" alt="0% Telemetría" />
</p>

---

## Qué hace Isla

Isla vive discretamente en el borde superior de tu pantalla y se expande solo cuando la necesitas:

- **Música y letras sincronizadas** — Compatible con Spotify, Apple Music, YouTube Music y reproductores de Windows mediante SMTC. Incluye seguimiento de letra en vivo **palabra a palabra**, vista lateral de letras, ajuste fino de sincronización y caché local de letras.
- **Estante rápido de archivos** — Arrastra cualquier archivo al borde superior para guardarlo temporalmente y sacarlo después hacia otra ventana o aplicación.
- **Audio y micrófono al instante** — Cambia de salida de audio, silencia el micrófono y recibe avisos fluidos al conectar auriculares o ajustar el volumen del sistema.
- **Temporizador, cronómetro y utilidades** — Reloj integrado, recorte rápido de pantalla y modo *No suspender* sin abrir ventanas extra.
- **Ligero, nativo y privado** — Construido en C# / WPF sobre .NET 10, sin Electron, sin anuncios, sin telemetría oculta y con código público y auditable.
- **Bilingüe (Español / English)** — Cambia el idioma de toda la interfaz en tiempo real desde Ajustes.

---

## Instalación

1. Descarga la última versión desde [**GitHub Releases**](https://github.com/Arkan-Studio/Isla/releases).
2. Ejecuta `Isla-Setup.exe` y sigue el asistente.
3. Isla se inicia lista en el borde superior de tu monitor.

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
- **Letras en caché local:** las letras guardadas se almacenan únicamente en tu equipo y puedes borrarlas cuando quieras desde Ajustes.
- **Comentarios voluntarios:** si decides enviarnos un reporte o sugerencia desde Ajustes o el desinstalador, solo se envía exactamente lo que ves en pantalla.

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
└── LICENSE                # Licencia de código disponible (uso personal, todos los derechos reservados)
```

---

## Contribuir y soporte

- **¿Encontraste un error?** Abre un [Reporte de error](https://github.com/Arkan-Studio/Isla/issues/new?template=bug_report.yml).
- **¿Tienes una idea o mejora?** Crea una [Sugerencia de función](https://github.com/Arkan-Studio/Isla/issues/new?template=feature_request.yml).
- **¿Quieres contribuir con código?** Consulta [CONTRIBUTING.md](./CONTRIBUTING.md) y el sistema de diseño en [Brand/DESIGN_SYSTEM.md](./Brand/DESIGN_SYSTEM.md).
- **Contacto directo:** `contacto.arkanstudio@gmail.com`

---

<p align="center">
  Hecho con cuidado por <strong><a href="https://github.com/Arkan-Studio">Arkan Studio</a></strong> · <a href="./LICENSE">Código disponible · Uso personal (Todos los derechos reservados)</a>
</p>
