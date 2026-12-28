using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace SurroundPlayer;

// searches lrclib.net, only when the button is clicked
public sealed partial class MainWindow
{
    record Hit(string TrackName, string ArtistName, string AlbumName, double? Duration, string SyncedLyrics, string PlainLyrics);
    static readonly HttpClient web = CreateClient();
    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SurroundPlayer/1.0");
        return client;
    }

    async void FindLyrics(object sender, RoutedEventArgs args)
    {
        var song = playing;
        if (song == null) { By.Text = "Play a song first."; return; }
        double seconds = feed?.Current?.Length.TotalSeconds ?? 0;
        var title = new TextBox { Header = "Song name", Text = song.Title };
        var artist = new TextBox { Header = "Artist (optional)", Text = song.Artist == "Unknown artist" ? "" : song.Artist };
        var search = new Button { Content = "Search" };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var results = new ListView { Height = 180 };
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8, Width = 440 };
        foreach (var item in new UIElement[] { title, artist, search, note, results, new ScrollViewer { Height = 140, Content = preview } })
            panel.Children.Add(item);
        var dialog = new ContentDialog { Title = "Find lyrics", Content = panel, PrimaryButtonText = "Use these lyrics",
            CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false, XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme };
        List<Hit> hits = new();

        async Task Search()
        {
            search.IsEnabled = false; note.Text = "Searching..."; results.Items.Clear(); preview.Text = "";
            dialog.IsPrimaryButtonEnabled = false;
            try
            {
                var url = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(title.Text.Trim());
                if (artist.Text.Trim().Length > 0) url += "&artist_name=" + Uri.EscapeDataString(artist.Text.Trim());
                var found = JsonSerializer.Deserialize<List<Hit>>(await web.GetStringAsync(url),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                // closest length first, then timed lyrics first
                hits = found.Where(h => h.SyncedLyrics != null || h.PlainLyrics != null)
                    .OrderBy(h => seconds > 0 && Math.Abs((h.Duration ?? 0) - seconds) > 3)
                    .ThenBy(h => h.SyncedLyrics == null).ToList();
                foreach (var h in hits)
                    results.Items.Add($"{h.TrackName} - {h.ArtistName} | {h.AlbumName} | " +
                        $"{Clock(TimeSpan.FromSeconds(h.Duration ?? 0))} | {(h.SyncedLyrics != null ? "synced" : "plain")}");
                note.Text = hits.Count == 0 ? "Nothing found. Try a shorter song name or clear the artist." : "Pick a match.";
            }
            catch (Exception ex) { note.Text = "Search failed: " + ex.Message; }
            search.IsEnabled = true;
        }

        search.Click += async (_, _) => await Search();
        results.SelectionChanged += (_, _) =>
        {
            int i = results.SelectedIndex;
            dialog.IsPrimaryButtonEnabled = i >= 0;
            preview.Text = i >= 0 ? hits[i].SyncedLyrics ?? hits[i].PlainLyrics : "";
        };
        dialog.Opened += async (_, _) => await Search();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || results.SelectedIndex < 0) return;

        var pick = hits[results.SelectedIndex];
        try
        {
            var file = System.IO.Path.ChangeExtension(song.Path, pick.SyncedLyrics != null ? ".lrc" : ".txt");
            if (File.Exists(file)) File.Copy(file, file + ".bak", true);
            File.WriteAllText(file, pick.SyncedLyrics ?? pick.PlainLyrics);
            // an older timed file would otherwise hide the new plain one
            var timed = System.IO.Path.ChangeExtension(song.Path, ".lrc");
            if (pick.SyncedLyrics == null && File.Exists(timed)) File.Move(timed, timed + ".bak", true);
            if (playing == song) LoadLyrics(song.Path);
        }
        catch (Exception ex) { By.Text = "Couldn't save lyrics: " + ex.Message; }
    }
}
