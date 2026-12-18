# Contribuir a Isla

¡Gracias por tu interés en mejorar **Isla by ARKAN**! Toda contribución —desde reportes claros de errores hasta pull requests— es bienvenida.

## Antes de empezar

1. Revisa los [Issues abiertos](https://github.com/Arkan-Studio/Isla/issues) para evitar duplicados.
2. Si vas a proponer un cambio grande o una nueva función visual, abre primero un issue para alinearnos en el diseño.
3. Familiarízate con nuestro manual de diseño en [Brand/DESIGN_SYSTEM.md](./Brand/DESIGN_SYSTEM.md).

## Estándares del proyecto

- **Sistema visual:** respeta los tokens de [Isla/DesignTokens.xaml](./Isla/DesignTokens.xaml), usa únicamente la tipografía **Geist** e iconos vectoriales estilo Lucide (`StrokeThickness = 1.65–1.8`).
- **Rendimiento:** evita sombras `DropShadowEffect` sobre contenedores con animaciones continuas, usa `ScaleTransform` en lugar de animar `Width`/`Height` en bucles y congela (`Freeze()`) pinceles y geometrías reutilizables.
- **Localización:** cualquier texto visible al usuario debe agregarse tanto en [Strings.es.xaml](./Isla/Strings.es.xaml) como en [Strings.en.xaml](./Isla/Strings.en.xaml).
- **Privacidad:** nunca agregues rastreo oculto ni conexiones externas sin consentimiento explícito del usuario.

## Flujo de desarrollo

```powershell
# 1. Haz fork y clona el repositorio
git clone https://github.com/TU-USUARIO/Isla.git
cd Isla

# 2. Crea una rama descriptiva
git checkout -b feat/mi-mejora

# 3. Compila y verifica que no haya advertencias ni errores
dotnet build Isla/Isla.csproj -c Release
```

## Convención de commits

Usamos mensajes claros y concisos:
- `feat:` nueva característica
- `fix:` corrección de error
- `ui:` mejora visual o de animación
- `docs:` documentación
- `refactor:` reorganización sin cambiar comportamiento

Al abrir tu Pull Request, describe brevemente el problema, la solución y adjunta capturas o GIF si hay cambios visuales.

## Licencia de las contribuciones y DCO

Isla es **código abierto (GPLv3)**. Usamos el principio *inbound = outbound*: tus contribuciones se publican bajo la misma licencia GPLv3 del proyecto y **conservas tus derechos de autor**; no se cede ningún derecho.

Para dejar constancia de que tienes derecho a aportar el código, usamos el [Developer Certificate of Origin (DCO)](https://developercertificate.org/). Firma cada commit con `Signed-off-by`:

```powershell
git commit -s -m "fix: describe el cambio"
```

Eso añade una línea `Signed-off-by: Tu Nombre <tu@correo>` y significa que aceptas el DCO. Los commits sin firma no se fusionarán.

Los nombres "Isla", "ARKAN" y "Arkan Studio" y los recursos de `Brand/` no están cubiertos por la GPL (ver [TRADEMARKS.md](./TRADEMARKS.md)).

## Dónde hablar de qué

- **Errores:** [Issues](https://github.com/Arkan-Studio/Isla/issues).
- **Ideas y preguntas:** también en [Issues](https://github.com/Arkan-Studio/Isla/issues).
