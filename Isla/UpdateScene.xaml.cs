using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>«Actualizando Isla»: icono, estado y progreso sobre negro.</summary>
public partial class UpdateScene : UserControl
{
    public UpdateScene()
    {
        InitializeComponent();
        Reset();
    }

    internal void Reset()
    {
        Title.Text = Loc.T("Actualizando Isla", "Updating Isla");
        Fill.BeginAnimation(WidthProperty, null);
        Fill.Width = 0;
        Report(0, Loc.T("Preparando la actualización…", "Preparing the update…"));
    }

    internal void Report(double progress, string? status = null)
    {
        if (status != null) Status.Text = status;
        Track.Visibility = Visibility.Visible;
        Choices.Visibility = Visibility.Collapsed;
        Fill.BeginAnimation(WidthProperty, new DoubleAnimation(Track.Width * Math.Clamp(progress, 0, 1), TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    /// <summary>Algo lo impidió. Devuelve true si se quiere repetir y false para abrir Isla como estaba.</summary>
    internal Task<bool> AskRetryAsync(string reason)
    {
        Title.Text = Loc.T("Isla no se actualizó", "Isla wasn't updated");
        Status.Text = reason;
        Track.Visibility = Visibility.Collapsed;
        Choices.Visibility = Visibility.Visible;
        OpenBtn.Content = Loc.T("Abrir Isla", "Open Isla");
        RetryBtn.Content = Loc.T("Reintentar", "Try again");

        var answer = new TaskCompletionSource<bool>();
        RoutedEventHandler open = (_, _) => answer.TrySetResult(false), retry = (_, _) => answer.TrySetResult(true);
        OpenBtn.Click += open;
        RetryBtn.Click += retry;
        return Wait();

        async Task<bool> Wait()
        {
            bool again = await answer.Task;
            OpenBtn.Click -= open;
            RetryBtn.Click -= retry;
            return again;
        }
    }
}
