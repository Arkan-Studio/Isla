# ARKAN · Sistema de Diseño y Manual de Marca

![Identidad oficial ARKAN](./arkan-banner-github.png)

> [!IMPORTANT]
> **ARKAN es el origen, no una app.** Cada producto vive con identidad propia (*Isla by ARKAN*, futuro reproductor, futuras utilidades), pero comparte la misma ingeniería visual, tipografía, silencio y estándar de calidad.

---

## 1. Filosofía de producto ("Cómo hacemos las cosas")

1. **Silencio visual primero:** la interfaz solo aparece cuando aporta valor y desaparece cuando no hace falta. Nada compite por atención.
2. **Nativo, pero elevado:** las apps de ARKAN respetan Windows, corren ligeras y rápidas, pero con el cuidado tipográfico y de detalle que suele faltar en escritorio.
3. **Cero fricción, cero ruido:** sin anuncios, sin telemetría oculta, sin casillas trampa en instaladores, sin pantallas de relleno.
4. **Honestidad funcional:** si el sistema operativo no permite hacer algo bien, no fingimos que funciona; diseñamos el flujo real más limpio posible.
5. **Un solo acento, nunca arcoíris:** la app vive en obsidiana y blanco; el color solo aparece cuando tiene un significado real (arte de álbum, estado activo o firma de marca).

---

## 2. Arquitectura de marca

- **Marca madre:** `ARKAN` (logotipo tipográfico arquitectónico liviano con monolito `Λ` en Cobre → Ámbar).
- **Isotipo / Avatar:** Monolito `Λ` sobre fondo Obsidiana (`#0A0A0D`). Se usa en GitHub, TikTok, *favicon* y sellos pequeños.
- **Nomenclatura de productos:** `<Producto> by ARKAN` (ej. **Isla by ARKAN**).
- **Iconos de aplicaciones:** *squircle* obsidiana monocromo con borde vítreo sutil y símbolo único del producto en su interior (como el icono 3A de **Isla**). En bandeja del sistema, versión simplificada sin caja exterior para lectura instantánea a 16–24 px.

---

## 3. Paleta oficial y tokens de superficie

### Marca (web, encabezados, avatares, acentos de origen)

| Token | Hex | Uso |
| :--- | :--- | :--- |
| `BrandObsidian` | `#0A0A0D` | Fondo maestro de marca, avatares y *hero* de la landing |
| `BrandWhite` | `#FAFAFC` | Logotipo, titulares y texto de máximo contraste |
| `BrandCopper` | `#EA580C` | Inicio del degradado del monolito `Λ` y acento de acción de marca |
| `BrandAmber` | `#FB923C` | Fin del degradado del monolito `Λ` y destellos sutiles |

### Interfaz de aplicaciones (4 niveles de profundidad)

| Token | Hex | Uso |
| :--- | :--- | :--- |
| `SurfaceCanvas` | `#09090B` | Fondo base de ventanas y lienzo principal |
| `SurfaceBase` | `#141417` | Barra lateral, paneles secundarios y contenedores base |
| `SurfaceElevated` | `#1E1E22` | Tarjetas de ajustes, controles agrupados y botones neutros |
| `SurfaceLine` | `#2B2B30` | Divisores de `1 px`, bordes de tarjetas y separadores |
| `TextPrimary` | `#F5F5F7` | Títulos, etiquetas principales y valores activos |
| `TextSecondary` | `#8E8E96` | Subtítulos, descripciones y metadatos |
| `TextMuted` | `#52525B` | Etiquetas de sección en mayúsculas y texto pasivo |
| `SystemAccent` | `#0A84FF` | Acciones primarias dentro de apps (switches activos, foco interactivo) |
| `Destructive` | `#FF453A` | Acciones irreversibles (cerrar, desinstalar, restablecer) |

---

## 4. Tipografía

**Familia única en todo el ecosistema:** **Geist** (`Regular`, `Medium`, `SemiBold`, `Bold`), embebida localmente en apps de escritorio y cargada en la web. Nunca mezclar fuentes del sistema (*Segoe UI*, *Arial*) con Geist.

| Rol | Peso | Tamaño | Tracking / Estilo |
| :--- | :--- | :--- | :--- |
| Titular de sección / ventana | `Bold` | `20–24 px` (web: `40–64 px`) | `-0.02em` |
| Título de tarjeta / fila | `Medium` / `SemiBold` | `13–15 px` | Normal |
| Cuerpo / descripción | `Regular` | `11.5–13 px` (web: `15–17 px`) | Altura de línea generosa (`1.5`) |
| Categoría / overline | `SemiBold` | `10.5–11 px` | `MAYÚSCULAS`, tracking `+0.08em`, `TextMuted` |

---

## 5. Iconografía y geometría

- **100 % vectorial:** trazos limpios tipo Lucide (`StrokeThickness = 1.65 px`, terminaciones y uniones redondeadas `Round`). Prohibido mezclar emojis o fuentes de iconos (*Segoe MDL2*).
- **Radios consistentes:**
  - Ventanas / modales: `20–22 px`
  - Tarjetas: `12–14 px`
  - Botones e inputs: `8–10 px`
  - Píldoras y chips: `999 px` (radio completo)
- **Bordes vítreos:** sobre superficies oscuras elevadas, usar borde `1 px` translúcido (`#1CFFFFFF` a `#28FFFFFF`) para definir volumen sin sombras exageradas.

---

## 6. Movimiento e interacción

- **Curvas físicas, nunca lineales:** *ease-out* exponencial o cúbico (`120–260 ms`) para entradas, *hover* y cambios de pestaña; scroll inercial suave.
- **Retroalimentación silenciosa:** cada botón responde con cambio sutil de superficie (`hover`) y ligera compresión/opacidad (`pressed`), sin saltos bruscos.
- **Atajos previsibles:** `Esc` cierra paneles secundarios y modales; rueda del mouse desplaza con suavidad donde el usuario espera.

---

## 7. Reglas para futuras apps ARKAN

Al construir tu próximo reproductor o cualquier herramienta nueva:
1. Empezar copiando `DesignTokens.xaml` + la carpeta `Fonts/` (Geist) de Isla.
2. Usar la misma estructura de **Ajustes con barra lateral izquierda + subcategorías**.
3. Empaquetar con el mismo **Instalador ARKAN** (un solo `.exe`, sin UAC obligatorio, instalación limpia en `%LocalAppData%\Programs\<App>`, firma `Publisher = Arkan`).
4. Registrar el producto en la landing de **ARKAN** como `<App> by ARKAN`.
