using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media;
using Windows.Storage;
using Windows.Storage.FileProperties;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
namespace SurroundPlayer;

public class Track
{
    public string Path { get; set; }
    public string Title { get; set; }
    public string Artist { get; set; }
    public string Album { get; set; }
    public string Length { get; set; }
    public bool Loved { get; set; }
    public string Heart => Loved ? "\u2665" : "";
}

public sealed partial class MainWindow : Window
{
    record State(List<Track> Tracks, Dictionary<string, List<string>> Lists, string Last, double Position,
        double[] Sliders, double[] Eq, bool On, bool Enhanced, bool Real, bool Shuffle, int Repeat, double[] Speakers, bool Manual, int Theme, int Material, bool OnTop, Dictionary<string, double[]> Profiles, double Crossfade, bool Match);
    static string Store => System.IO.Path.Combine(AppContext.BaseDirectory, "library.json");
    static readonly string[] Types = { ".mp3", ".wav", ".flac", ".m4a" };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    List<Track> tracks = new(), queue = new();
    Dictionary<string, List<string>> lists = new();
    WasapiOut output;
    Surround fx;
    Track playing;
    SystemMediaTransportControls smtc;
    TimeSpan resume;
    string view = "Songs", group;
    int repeat = 1;
    bool ticking, ready;

    Slider[] Bands => new[] { B0, B1, B2, B3, B4 };
    Slider[] Sliders => new[] { Amount, BassLevel, Echo, Spin, Vol, Spread, Distance, FrontLevel, CenterLevel, SideLevel, RearLevel, Widen, Balance, Cutoff, Tail, RearDelay, Shadow };

    public MainWindow()
    {
        InitializeComponent();
        Title = "Surround Player";
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1300, 850));
        Load();
        ready = true;
        ApplyPrefs();
        Nav.SelectedItem = Nav.MenuItems[0];
        Refresh();
        Draw();
        smtc = SystemMediaTransportControlsInterop.GetForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsNextEnabled = smtc.IsPreviousEnabled = true;
        smtc.ButtonPressed += (_, e) => DispatcherQueue.TryEnqueue(() =>
        {
            if (e.Button == SystemMediaTransportControlsButton.Next) Next(null, null);
            else if (e.Button == SystemMediaTransportControlsButton.Previous) Prev(null, null);
            else Toggle(null, null);
        });
        timer.Tick += (_, _) => Tick();
        HookCompare();
        Root.PreviewKeyDown += Keys;
        timer.Start();
        Closed += (_, _) => { Save(); timer.Stop(); Stop(); };
    }

    static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    // library views
    List<Track> Shown()
    {
        IEnumerable<Track> q = tracks;
        if (view == "Favorites") q = q.Where(t => t.Loved);
        else if (view == "Artists" && group != null) q = q.Where(t => t.Artist == group);
        else if (view == "Albums" && group != null) q = q.Where(t => t.Album == group);
        else if (view.StartsWith("pl:") && lists.TryGetValue(view[3..], out var paths))
            q = paths.Select(p => tracks.FirstOrDefault(t => t.Path == p)).Where(t => t != null);
        if (view == "Queue") q = queue;
        var text = Search.Text.Trim();
        if (text.Length > 0)
            q = q.Where(t => $"{t.Title} {t.Artist} {t.Album}".Contains(text, StringComparison.OrdinalIgnoreCase));
        int order = Sort.SelectedIndex;
        if (view != "Queue" && !view.StartsWith("pl:") && order > 0)
            q = q.OrderBy(t => order == 1 ? t.Title : t.Artist);
        return q.ToList();
    }

    void Refresh()
    {
        bool words = view == "Lyrics", sound = view == "Sound", settings = view == "Settings", grouped = view == "Artists" && group == null, grid = view == "Albums" && group == null;
        SoundView.Visibility = sound ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        LyricsView.Visibility = words ? Visibility.Visible : Visibility.Collapsed;
        LibraryView.Visibility = words || sound || settings ? Visibility.Collapsed : Visibility.Visible;
        Heading.Text = view == "Queue" ? "Play queue" : group ?? (view.StartsWith("pl:") ? view[3..] : view);
        Groups.Visibility = grouped ? Visibility.Visible : Visibility.Collapsed;
        Albums.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        if (grid) Albums.ItemsSource = Cards(Search.Text.Trim());
        List.Visibility = grouped || grid ? Visibility.Collapsed : Visibility.Visible;
        if (grouped)
            Groups.ItemsSource = tracks.Select(t => t.Artist).Distinct()
                .Where(n => n.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).Order().ToList();
        else if (!grid) { List.ItemsSource = Shown(); List.SelectedItem = playing; }
    }

    void Go(NavigationView s, NavigationViewSelectionChangedEventArgs e)
    {
        if (e.SelectedItem is NavigationViewItem { Tag: string tag }) { view = tag; group = null; Refresh(); Animate(tag == "Lyrics" ? LyricsView : tag == "Sound" ? SoundView : tag == "Settings" ? SettingsView : LibraryView); }
    }
    void Searched(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e) => Refresh();
    void OpenGroup(object s, ItemClickEventArgs e) { group = (string)e.ClickedItem; Search.Text = ""; Refresh(); }

    async void Invoked(NavigationView s, NavigationViewItemInvokedEventArgs e)
    {
        if (e.InvokedItemContainer.Content as string != "New playlist") return;
        var box = new TextBox { PlaceholderText = "Playlist name" };
        var dialog = new ContentDialog { Title = "New playlist", Content = box, PrimaryButtonText = "Create",
            CloseButtonText = "Cancel", XamlRoot = Root.XamlRoot };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = box.Text.Trim();
        if (name.Length == 0 || lists.ContainsKey(name)) return;
        lists[name] = new(); AddPlaylistItem(name); Save();
    }

    void AddPlaylistItem(string name)
    {
        var item = new NavigationViewItem { Content = name, Tag = "pl:" + name, Icon = new SymbolIcon(Symbol.List) };
        var delete = new MenuFlyoutItem { Text = "Delete playlist" };
        delete.Click += (_, _) => { lists.Remove(name); Nav.MenuItems.Remove(item); Nav.SelectedItem = Nav.MenuItems[0]; Save(); };
        item.ContextFlyout = new MenuFlyout { Items = { delete } };
        Nav.MenuItems.Insert(Nav.MenuItems.Count - 1, item);
    }

    void Menu(object s, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not Track t) return;
        var menu = new MenuFlyout();
        void Item(string text, Action act)
        {
            var i = new MenuFlyoutItem { Text = text };
            i.Click += (_, _) => { act(); Save(); Refresh(); };
            menu.Items.Add(i);
        }
        Item(t.Loved ? "Remove from favorites" : "Add to favorites", () => { t.Loved = !t.Loved; ShowLove(); });
        foreach (var name in lists.Keys)
            Item("Add to " + name, () => { if (!lists[name].Contains(t.Path)) lists[name].Add(t.Path); });
        if (view.StartsWith("pl:")) Item("Remove from this playlist", () => lists[view[3..]].Remove(t.Path));
        Item("Remove from library", () => tracks.Remove(t));
        menu.ShowAt(List, e.GetPosition(List));
    }

    void ShowLove() => Love.IsChecked = playing?.Loved == true;
    void ToggleLove(object s, RoutedEventArgs e)
    {
        if (playing == null) { ShowLove(); return; }
        playing.Loved = Love.IsChecked == true; Save(); Refresh();
    }

    void Status(bool on)
    {
        PlayIcon.Glyph = on ? "\uF8AE" : "\uF5B0";
        Animate(PlayIcon, 8);
        smtc.PlaybackStatus = on ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
    }

    void Show_(Track t)
    {
        playing = t; Msg.Text = t.Title; By.Text = t.Artist + " \u00B7 " + t.Album;
        ShowLove(); ShowArt(t.Path); LoadLyrics(t.Path); List.SelectedItem = t;
        Animate(Art, 12); Animate(Msg, 12);
    }

    void ShowRepeat()
    {
        RepeatIcon.Glyph = repeat == 2 ? "\uE8ED" : "\uE8EE";
        RepeatIcon.Opacity = repeat == 0 ? .35 : 1;
        ToolTipService.SetToolTip(RepeatBtn, "Repeat: " + new[] { "off", "all", "one" }[repeat]);
    }
    void CycleRepeat(object s, RoutedEventArgs e) { repeat = (repeat + 1) % 3; ShowRepeat(); Prepare(); }

    // sound
    void Apply()
    {
        if (!ready) return;
        Spread.IsEnabled = Distance.IsEnabled = !Manual.IsOn;
        Draw();
        if (feed != null) { feed.Fade = (float)Crossfade.Value; feed.Match = Match.IsOn; }
        if (fx == null) return;
        fx.Enabled = On.IsOn; fx.Enhanced = Enhanced.IsOn; Move();
        float front = (float)FrontLevel.Value, side = (float)SideLevel.Value, rear = (float)RearLevel.Value;
        fx.Mix = new[] { front, front, (float)CenterLevel.Value, 1, rear, rear, side, side };
        fx.Widen = (float)Widen.Value;
        fx.Balance = (float)Balance.Value; fx.Cutoff = (float)Cutoff.Value; fx.Tail = (float)Tail.Value;
        fx.RearDelay = (float)RearDelay.Value; fx.Shadow = (float)Shadow.Value;
        fx.Amount = (float)Amount.Value; fx.Bass = (float)BassLevel.Value;
        fx.Echo = (float)Echo.Value * .5f; fx.Spin = (float)Spin.Value; fx.Volume = (float)Vol.Value;
        fx.SetEq(Bands.Select(b => comparing ? 0 : b.Value).ToArray());
        if (comparing) { fx.Enabled = false; fx.Balance = 0; fx.Widen = 1; }
    }
    void Changed(object s, RangeBaseValueChangedEventArgs e) => Apply();
    void Toggled(object s, RoutedEventArgs e) => Apply();
    void ModeChanged(object s, RoutedEventArgs e) { var at = feed?.Current?.Time; if (at != null) { Stop(); Play(playing, at.Value); } }

    void Preset(object s, RoutedEventArgs e)
    {
        var (db, echo) = (string)((Button)s).Content switch
        {
            "Music" => (new[] { 3, 1, 0, 2, 3 }, .15),
            "Movie" => (new[] { 4, 0, 1, 3, 2 }, .4),
            "Bass boost" => (new[] { 8, 5, 0, 0, 1 }, .1),
            "Ambient" => (new[] { 3, 0, -1, 1, 3 }, .8),
            _ => (new[] { 0, 0, 0, 0, 0 }, 0.0)
        };
        for (int i = 0; i < 5; i++) Bands[i].Value = db[i];
        Echo.Value = echo;
    }

    async void ShowArt(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 480);
            if (thumb == null || thumb.Type != ThumbnailType.Image) { Art.Source = null; return; }
            var image = new BitmapImage();
            await image.SetSourceAsync(thumb);
            if (playing?.Path == path) Art.Source = image;
        }
        catch { Art.Source = null; }
    }

    // files
    async Task Add(IEnumerable<string> paths)
    {
        foreach (var path in paths.ToList())
        {
            if (!Types.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant()) || tracks.Any(t => t.Path == path)) continue;
            var track = new Track { Path = path, Title = System.IO.Path.GetFileNameWithoutExtension(path),
                Artist = "Unknown artist", Album = "Unknown album", Length = "" };
            try
            {
                var p = await (await StorageFile.GetFileFromPathAsync(path)).Properties.GetMusicPropertiesAsync();
                if (!string.IsNullOrWhiteSpace(p.Title)) track.Title = p.Title;
                if (!string.IsNullOrWhiteSpace(p.Artist)) track.Artist = p.Artist;
                if (!string.IsNullOrWhiteSpace(p.Album)) track.Album = p.Album;
                track.Length = Clock(p.Duration);
            }
            catch { } // no readable tags: keep the file name
            tracks.Add(track);
        }
        Save(); Refresh();
    }

    nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    async void AddSongs(object s, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        foreach (var t in Types) picker.FileTypeFilter.Add(t);
        await Add((await picker.PickMultipleFilesAsync()).Select(f => f.Path));
    }

    async void AddFolder(object s, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        await Add(Directory.EnumerateFiles(folder.Path, "*", options));
    }

    void OnDragOver(object s, DragEventArgs e) => e.AcceptedOperation = DataPackageOperation.Copy;
    async void OnDrop(object s, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
            await Add((await e.DataView.GetStorageItemsAsync()).OfType<StorageFile>().Select(f => f.Path));
    }

    void Save()
    {
        if (!ready) return;
        try
        {
            File.WriteAllText(Store, JsonSerializer.Serialize(new State(tracks, lists, playing?.Path,
                (feed?.Current?.Time ?? resume).TotalSeconds, Sliders.Select(x => x.Value).ToArray(),
                Bands.Select(x => x.Value).ToArray(), On.IsOn, Enhanced.IsOn, Real.IsOn, Shuffle.IsChecked == true, repeat, angle.Concat(dist).ToArray(), Manual.IsOn, Theme.SelectedIndex, Material.SelectedIndex, OnTop.IsOn, profiles, Crossfade.Value, Match.IsOn)));
        }
        catch (Exception ex) { By.Text = "Couldn't save: " + ex.Message; }
    }

    void Load()
    {
        try
        {
            var st = JsonSerializer.Deserialize<State>(File.ReadAllText(Store));
            tracks = st.Tracks.Where(t => File.Exists(t.Path)).ToList();
            lists = st.Lists;
            foreach (var name in lists.Keys) AddPlaylistItem(name);
            for (int i = 0; i < Math.Min(st.Sliders.Length, Sliders.Length); i++) Sliders[i].Value = st.Sliders[i];
            for (int i = 0; i < 5; i++) Bands[i].Value = st.Eq[i];
            if (st.Speakers?.Length == 16) { angle = st.Speakers[..8]; dist = st.Speakers[8..]; }
            profiles = st.Profiles ?? new(); ListProfiles(); Crossfade.Value = st.Crossfade; Match.IsOn = st.Match;
            Theme.SelectedIndex = st.Theme; Material.SelectedIndex = st.Material; OnTop.IsOn = st.OnTop;
            Manual.IsOn = st.Manual;
            On.IsOn = st.On; Enhanced.IsOn = st.Enhanced; Real.IsOn = st.Real; Shuffle.IsChecked = st.Shuffle;
            repeat = st.Repeat; ShowRepeat();
            var last = tracks.FirstOrDefault(t => t.Path == st.Last);
            if (last != null) { Show_(last); resume = TimeSpan.FromSeconds(st.Position); }
        }
        catch { } // first run or unreadable file: start empty
    }
}
