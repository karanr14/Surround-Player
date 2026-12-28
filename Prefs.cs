using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace SurroundPlayer;

public sealed partial class MainWindow
{
    DispatcherTimer sleep;

    void ApplyPrefs()
    {
        Root.RequestedTheme = (ElementTheme)Math.Max(0, Theme.SelectedIndex);
        SystemBackdrop = Material.SelectedIndex == 1 ? new DesktopAcrylicBackdrop() : new MicaBackdrop();
        if (AppWindow.Presenter is OverlappedPresenter window) window.IsAlwaysOnTop = OnTop.IsOn;
    }

    void PrefsChanged(object s, SelectionChangedEventArgs e) { if (ready) { ApplyPrefs(); Save(); } }
    void OnTopChanged(object s, RoutedEventArgs e) { if (ready) { ApplyPrefs(); Save(); } }

    void SleepChanged(object s, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        sleep?.Stop();
        int minutes = new[] { 0, 15, 30, 60 }[Math.Max(0, SleepFor.SelectedIndex)];
        if (minutes == 0) return;
        sleep = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
        sleep.Tick += (_, _) =>
        {
            sleep.Stop();
            if (output != null) { output.Pause(); Status(false); }
            SleepFor.SelectedIndex = 0;
        };
        sleep.Start();
    }

    void ResetSound(object s, RoutedEventArgs e)
    {
        ready = false;
        double[] start = { 1, .7, .2, 0, Vol.Value, 1, 1, 1, 1, 1, 1, 1, 0, 120, .6, 1, 1 };
        for (int i = 0; i < start.Length; i++) Sliders[i].Value = start[i];
        foreach (var band in Bands) band.Value = 0;
        ready = true;
        Apply(); Save();
    }
}
