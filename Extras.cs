using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
namespace SurroundPlayer;

public class AlbumCard
{
    public string Name { get; set; }
    public string Artist { get; set; }
    public BitmapImage Cover { get; set; }
}

public sealed partial class MainWindow
{
    readonly Dictionary<string, BitmapImage> covers = new();

    List<AlbumCard> Cards(string search) => tracks.GroupBy(t => t.Album)
        .Where(g => g.Key.Contains(search, StringComparison.OrdinalIgnoreCase)).OrderBy(g => g.Key)
        .Select(g => new AlbumCard { Name = g.Key, Artist = g.First().Artist, Cover = Cover(g.Key, g.First().Path) }).ToList();

    BitmapImage Cover(string album, string path)
    {
        if (covers.TryGetValue(album, out var image)) return image;
        covers[album] = image = new BitmapImage { DecodePixelWidth = 320 };
        LoadCover(image, path);
        return image;
    }

    static async void LoadCover(BitmapImage image, string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 320);
            if (thumb?.Type == ThumbnailType.Image) await image.SetSourceAsync(thumb);
        }
        catch { } // no cover: the note icon stays visible
    }

    // fade in and slide up
    static void Animate(UIElement target, double from = 24)
    {
        var move = new TranslateTransform();
        target.RenderTransform = move;
        var board = new Storyboard();
        void Add(DependencyObject o, string property, double start, double end)
        {
            var a = new DoubleAnimation { From = start, To = end, Duration = TimeSpan.FromMilliseconds(280),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(a, o);
            Storyboard.SetTargetProperty(a, property);
            board.Children.Add(a);
        }
        Add(target, "Opacity", 0, 1);
        Add(move, "Y", from, 0);
        board.Begin();
    }

    void OpenAlbum(object s, ItemClickEventArgs e)
    {
        group = ((AlbumCard)e.ClickedItem).Name; Search.Text = ""; Refresh(); Animate(LibraryView);
    }

    void ShufflePlay(object s, RoutedEventArgs e)
    {
        queue = Shown(); if (queue.Count == 0) return;
        Shuffle.IsChecked = true;
        Play(queue[Random.Shared.Next(queue.Count)]);
    }

    void Sorted(object s, SelectionChangedEventArgs e) { if (ready) Refresh(); }
}
