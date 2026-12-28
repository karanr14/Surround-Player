using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Windows.System;
namespace SurroundPlayer;

public sealed partial class MainWindow
{
    Feed feed;
    Clip upcoming;
    bool comparing;
    List<(TimeSpan At, string Text)> lyrics = new();
    Dictionary<string, double[]> profiles = new();

    void Stop()
    {
        if (output != null) { output.PlaybackStopped -= Failed; output.Dispose(); output = null; }
        if (feed?.Current != null) { feed.Current.Cancel = true; }
        feed = null; fx = null;
        PlayIcon.Glyph = "\uF5B0";
    }

    async void Play(Track t, TimeSpan from = default)
    {
        if (t == null) return;
        var clip = upcoming?.Track == t ? upcoming : new Clip(t);
        upcoming = null;
        clip.Seek(from.TotalSeconds);
        Show_(t);
        while (!clip.Ready && !clip.Done) await Task.Delay(15);
        if (playing != t) return; // another song was picked meanwhile
        if (clip.Error != null) { By.Text = "Couldn't play this: " + clip.Error; return; }
        try
        {
            if (feed == null || feed.WaveFormat.Channels != clip.Channels) Open(clip.Channels);
            lock (feed) { if (feed.Current != null && feed.Current != clip) feed.Current.Cancel = true; feed.Current = clip; feed.Next = null; }
            output.Play();
            Status(true); Prepare(); Save();
        }
        catch (Exception ex) { Stop(); By.Text = "Couldn't play this: " + ex.Message; }
    }

    void Open(int channels)
    {
        Stop();
        feed = new Feed(channels);
        feed.Advanced += c => DispatcherQueue.TryEnqueue(() =>
        {
            if (c == null) { output?.Pause(); Status(false); return; }
            upcoming = null; Show_(c.Track); Prepare(); Save();
        });
        fx = new Surround(feed, Real.IsOn);
        Apply();
        output = new WasapiOut(AudioClientShareMode.Shared, 60);
        output.PlaybackStopped += Failed;
        output.Init(fx);
    }

    void Failed(object s, StoppedEventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        Stop(); if (e.Exception != null) By.Text = e.Exception.Message;
    });

    Track Following()
    {
        if (queue.Count == 0) queue = Shown();
        if (repeat == 2) return playing;
        if (queue.Count == 0) return null;
        int i = queue.IndexOf(playing);
        if (Shuffle.IsChecked == true && queue.Count > 1)
            return queue[(i + 1 + Random.Shared.Next(queue.Count - 1)) % queue.Count];
        return i + 1 < queue.Count ? queue[i + 1] : repeat == 1 ? queue[0] : null;
    }

    void Picked(object s, ItemClickEventArgs e) { queue = Shown(); Play((Track)e.ClickedItem); }
    void PlayAll(object s, RoutedEventArgs e) { queue = Shown(); if (queue.Count > 0) Play(queue[0]); }

    // load the next song before it is needed
    void Prepare()
    {
        if (feed == null) return;
        var next = Following();
        if (upcoming != null) upcoming.Cancel = true;
        upcoming = next == null ? null : new Clip(next);
        lock (feed) feed.Next = upcoming;
    }

    void Next(object s, RoutedEventArgs e) => Play(upcoming?.Track ?? Following() ?? queue.FirstOrDefault());
    void Prev(object s, RoutedEventArgs e)
    {
        if (queue.Count > 0) Play(queue[(Math.Max(0, queue.IndexOf(playing)) - 1 + queue.Count) % queue.Count]);
    }
    void ShuffleChanged(object s, RoutedEventArgs e) => Prepare();
    void Toggle(object s, RoutedEventArgs e)
    {
        if (feed?.Current == null) { Play(playing ?? Shown().FirstOrDefault(), resume); resume = default; }
        else if (output.PlaybackState == PlaybackState.Playing) { output.Pause(); Status(false); }
        else { output.Play(); Status(true); }
    }
    void Seeked(object s, RangeBaseValueChangedEventArgs e)
    {
        var c = feed?.Current;
        if (!ticking && c != null) c.Seek(c.Length.TotalSeconds * e.NewValue);
    }

    void Tick()
    {
        var c = feed?.Current;
        if (c == null) return;
        ticking = true;
        Seek.Value = c.Time.TotalSeconds / Math.Max(1, c.Length.TotalSeconds);
        ticking = false;
        Elapsed.Text = Clock(c.Time); Total.Text = Clock(c.Length);
        int line = lyrics.FindLastIndex(l => l.At <= c.Time);
        if (line >= 0 && LyricsView.SelectedIndex != line)
        {
            LyricsView.SelectedIndex = line;
            LyricsView.ScrollIntoView(LyricsView.SelectedItem);
        }
    }

    void LoadLyrics(string path)
    {
        lyrics = new();
        try
        {
            var file = System.IO.Path.ChangeExtension(path, ".lrc");
            if (!File.Exists(file))
            {
                var plain = System.IO.Path.ChangeExtension(path, ".txt");
                if (File.Exists(plain)) lyrics = File.ReadLines(plain).Select(t => (TimeSpan.MaxValue, t)).ToList();
            }
            else
                foreach (var row in File.ReadLines(file))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(row, @"^\[(\d+):(\d+(?:\.\d+)?)\](.*)");
                    if (m.Success) lyrics.Add((TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) * 60 +
                        double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)), m.Groups[3].Value.Trim()));
                }
        }
        catch (IOException) { }
        LyricsView.ItemsSource = lyrics.Count > 0 ? lyrics.Select(l => l.Text).ToList()
            : new List<string> { "No lyrics yet. Click Find lyrics." };
    }

    // hold to hear the original
    void HookCompare()
    {
        Compare.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => { comparing = true; Apply(); }), true);
        foreach (var ev in new[] { UIElement.PointerReleasedEvent, UIElement.PointerCaptureLostEvent, UIElement.PointerExitedEvent })
            Compare.AddHandler(ev, new PointerEventHandler((_, _) => { if (comparing) { comparing = false; Apply(); } }), true);
    }

    void Keys(object s, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return;
        var c = feed?.Current;
        if (e.Key == VirtualKey.Space) Toggle(null, null);
        else if (e.Key is VirtualKey.Left or VirtualKey.Right && c != null)
            c.Seek(c.Time.TotalSeconds + (e.Key == VirtualKey.Left ? -5 : 5));
        else if (e.Key == VirtualKey.Up) Vol.Value += .05;
        else if (e.Key == VirtualKey.Down) Vol.Value -= .05;
        else return;
        e.Handled = true;
    }

    void Mini(object s, RoutedEventArgs e)
    {
        bool mini = MiniButton.IsChecked == true;
        Nav.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = mini || OnTop.IsOn;
        AppWindow.Resize(mini ? new Windows.Graphics.SizeInt32(1000, 190) : new Windows.Graphics.SizeInt32(1300, 850));
    }

    void SaveSound(object s, RoutedEventArgs e)
    {
        var name = ProfileBox.Text.Trim(); if (name.Length == 0) return;
        profiles[name] = Sliders.Concat(Bands).Select(x => x.Value).ToArray();
        ListProfiles(); Save();
    }
    void ListProfiles() => ProfileBox.ItemsSource = profiles.Keys.ToList();
    void LoadSound(object s, SelectionChangedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not string n || !profiles.TryGetValue(n, out var v)) return;
        var all = Sliders.Concat(Bands).ToArray();
        ready = false;
        for (int i = 0; i < Math.Min(v.Length, all.Length); i++) if (all[i] != Vol) all[i].Value = v[i];
        ready = true; Apply(); Save();
    }
}
