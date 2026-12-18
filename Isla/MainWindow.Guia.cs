using System;
using System.Collections.Generic;
using System.Windows;

namespace Isla;

public partial class MainWindow
{
    private enum GuideStep { Intro, Open, Music, Volume, Shelf, Tools, End }

    private IslandCard? _card;
    private List<GuideStep>? _guide;
    private int _guideAt;
    private bool _guideDone;

    private const double CardGap = 12;

    private void ShowCard(Action onDismiss)
    {
        CloseCard();
        var card = new IslandCard();
        _card = card;
        card.Dismissed += onDismiss;
        card.Closed += (_, _) => { if (ReferenceEquals(_card, card)) _card = null; };
        SetTucked(false);
        UpdateVisibility();
        PlaceCard();
    }

    private void CloseCard()
    {
        _card?.FadeOut();
        _card = null;
        _lastActivity = Environment.TickCount64;
    }

    /// <summary>Deja la tarjeta justo debajo de la isla, plegada o desplegada.</summary>
    private void PlaceCard()
    {
        if (SettingsOpen) PlaceSettings(_settingsWindow!);
        if (_card is not { } card) return;
        double height = !_expanded ? CompactH : _noticeActive ? ExpandedH + NoticeRoom : ExpandedH;
        double x = S.Position switch
        {
            "Left" => Left + 12,
            "Right" => Left + Width - 12,
            _ => Left + Width / 2,
        };
        card.Place(x, Top + 6 + height * S.Scale + CardGap, S.Position);
        card.Visibility = _fullscreen || _settingsWindow is { IsVisible: true } ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>Guía rápida: se ofrece la primera vez y se puede repetir desde Ajustes → Sistema.</summary>
    internal void StartGuide(bool skipIntro = false)
    {
        CloseSettings();
        _fullscreen = false;
        PlaceWindow();
        BringIslandToTop();
        _peekTimer.Stop();
        SetLyricsOpen(false);
        SetExpanded(false);

        _guide = new List<GuideStep> { GuideStep.Intro, GuideStep.Open, GuideStep.Music };
        if (S.WheelVolume) _guide.Add(GuideStep.Volume);
        if (S.ShelfDragOpen) _guide.Add(GuideStep.Shelf);
        _guide.Add(GuideStep.Tools);
        _guide.Add(GuideStep.End);
        ShowCard(EndGuide);
        GoToGuideStep(skipIntro ? 1 : 0);
        _card?.Show();
        PlaceCard();
    }

    private void EndGuide()
    {
        _guide = null;
        CloseCard();
    }

    private void GoToGuideStep(int index)
    {
        if (_guide == null) return;
        _guideAt = Math.Clamp(index, 0, _guide.Count - 1);
        _guideDone = _guide[_guideAt] == GuideStep.Music && _hasMedia;
        if (!_mouseOver && _guide[_guideAt] != GuideStep.Music) SetExpanded(false);
        RenderGuide();
    }

    /// <summary>La isla avisa de que el usuario acaba de hacer el gesto que se le pedía.</summary>
    private void GuideDid(GuideStep step)
    {
        if (_guide == null || _guideDone || _guide[_guideAt] != step) return;
        _guideDone = true;
        RenderGuide();
    }

    private void RenderGuide()
    {
        if (_card is not { } card || _guide == null) return;
        var step = _guide[_guideAt];
        var (icon, title, body, hint, done) = step switch
        {
            GuideStep.Intro => ("SparkleGeo",
                Loc.T("Te damos la bienvenida a Isla", "Welcome to Isla"),
                Loc.T("Isla vive en el borde superior de tu pantalla: es la píldora que ves aquí arriba. ¿Quieres una guía rápida? Toma menos de un minuto.",
                      "Isla lives at the top edge of your screen: it's the pill right above. Want a quick tour? It takes less than a minute."),
                "", ""),
            GuideStep.Open => ("PointerGeo",
                Loc.T("Ábrela con un clic", "Open it with a click"),
                Loc.T("Haz clic en la píldora para desplegarla. Al alejar el mouse se pliega sola.",
                      "Click the pill to expand it. Move the mouse away and it folds back on its own."),
                Loc.T("Pruébalo: haz clic en la píldora", "Try it: click the pill"),
                Loc.T("¡Eso es! Así se abre Isla", "That's it! That's how Isla opens")),
            GuideStep.Music => ("MusicNoteGeo",
                Loc.T("Tu música, siempre a mano", "Your music, always at hand"),
                Loc.T("Reproduce algo en Spotify, Apple Music o YouTube Music y aparecerá aquí, con controles y la letra sincronizada cuando esté disponible.",
                      "Play something on Spotify, Apple Music or YouTube Music and it shows up here, with controls and synced lyrics when available."),
                Loc.T("Pruébalo: pon una canción", "Try it: play a song"),
                Loc.T("Isla ya reconoce tu música", "Isla already sees your music")),
            GuideStep.Volume => ("VolumeWaveHighGeo",
                Loc.T("Cambia el volumen con la rueda", "Change the volume with the wheel"),
                Loc.T("Pon el mouse sobre la píldora y gira la rueda. En un portátil, desliza dos dedos por el panel táctil.",
                      "Hover the pill and scroll the wheel. On a laptop, slide two fingers on the touchpad."),
                Loc.T("Pruébalo: gira la rueda sobre la píldora", "Try it: scroll over the pill"),
                Loc.T("¡Perfecto! Volumen bajo control", "Perfect! Volume under control")),
            GuideStep.Shelf => ("ShelfGeo",
                Loc.T("Guarda archivos por un momento", "Hold files for a moment"),
                Loc.T("Arrastra un archivo hasta la píldora y suéltalo. Cuando lo necesites, arrástralo desde el estante a cualquier app.",
                      "Drag a file onto the pill and drop it. When you need it, drag it from the shelf into any app."),
                Loc.T("Pruébalo: suelta un archivo en la píldora", "Try it: drop a file on the pill"),
                Loc.T("¡Listo! Tu archivo espera en el estante", "Done! Your file is waiting on the shelf")),
            GuideStep.Tools => ("SlidersGeo",
                Loc.T("Más herramientas con clic derecho", "More tools with a right-click"),
                Loc.T("Temporizador, salida de audio, micrófono y «No suspender», sin abrir otras ventanas.",
                      "Timer, audio output, microphone and Keep Awake, without opening other windows."),
                Loc.T("Pruébalo: clic derecho en la píldora", "Try it: right-click the pill"),
                Loc.T("¡Genial! Ya conoces las herramientas", "Great! Now you know the tools")),
            _ => ("CheckGeo",
                Loc.T("Todo listo", "You're all set"),
                Loc.T("Cuando no la usas, Isla se guarda en el borde: haz clic en la rayita para traerla de vuelta. Ajustes está en su icono, junto al reloj, y ahí puedes repetir esta guía.",
                      "When you're not using it, Isla tucks into the edge: click the small handle to bring it back. Settings lives in its icon next to the clock, and you can replay this tour from there."),
                "", ""),
        };

        card.Describe(icon, title, body);
        card.Hint(_guideDone ? done : hint, _guideDone);
        card.Dots(step == GuideStep.Intro ? 0 : _guide.Count - 1, _guideAt - 1);
        if (step == GuideStep.Intro)
            card.Buttons((Loc.T("Ahora no", "Not now"), EndGuide), null, (Loc.T("Empezar", "Start"), () => GoToGuideStep(1)));
        else if (step == GuideStep.End)
            card.Buttons((Loc.T("Abrir Ajustes", "Open Settings"), () => { EndGuide(); OpenSettings(); }), null, (Loc.T("Listo", "Done"), EndGuide));
        else
            card.Buttons((Loc.T("Saltar guía", "Skip tour"), EndGuide),
                _guideAt > 1 ? (Loc.T("Atrás", "Back"), () => GoToGuideStep(_guideAt - 1)) : null,
                (Loc.T("Siguiente", "Next"), () => GoToGuideStep(_guideAt + 1)));
        PlaceCard();
    }
}
