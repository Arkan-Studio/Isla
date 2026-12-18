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

## Licencia de las contribuciones

Isla se distribuye bajo una [licencia de código disponible para uso personal](./LICENSE) con todos los derechos reservados por **Arkan Studio**. Los forks están permitidos únicamente para pruebas locales o para enviar Pull Requests a este repositorio oficial (sin redistribución pública de versiones derivadas). Al enviar un Pull Request, aceptas los términos de contribución indicados en [LICENSE](./LICENSE).
