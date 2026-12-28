using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
namespace SurroundPlayer;

// room dial: drag any speaker; while held you mostly hear that one
public sealed partial class MainWindow
{
    static readonly string[] Names = { "FL", "FR", "C", "LFE", "BL", "BR", "SL", "SR" };
    static readonly double[] Home = { -30, 30, 0, 0, -150, 150, -90, 90 };
    double[] angle = Home.ToArray(), dist = Enumerable.Repeat(1.0, 8).ToArray();
    readonly Border[] dots = new Border[8];
    int held = -1;

    void Build()
    {
        for (int r = 40; r <= 130; r += 30)
        {
            var ring = new Ellipse { Width = r * 2, Height = r * 2, StrokeThickness = 1,
                Stroke = new SolidColorBrush(Colors.Gray), Opacity = .5 };
            Canvas.SetLeft(ring, 160 - r); Canvas.SetTop(ring, 160 - r);
            Room.Children.Add(ring);
        }
        var head = new FontIcon { Glyph = "\uE7F6", FontSize = 40, Width = 40, Height = 40 };
        Canvas.SetLeft(head, 140); Canvas.SetTop(head, 140);
        Room.Children.Add(head);
        for (int i = 0; i < 8; i++)
        {
            if (i == 3) continue; // bass has no direction
            dots[i] = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20),
                Child = new TextBlock { Text = Names[i], FontSize = 13, Foreground = new SolidColorBrush(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Room.Children.Add(dots[i]);
        }
    }

    // Auto follows the Spread and Distance sliders; Manual keeps your own layout
    (double[] A, double[] D) Layout() => Manual.IsOn ? (angle, dist) :
        (Home.Select(h => Math.Abs(h) > 30 ? Math.Clamp(h * Spread.Value, -165, 165) : h).ToArray(),
         Enumerable.Repeat(Distance.Value, 8).ToArray());

    void Draw()
    {
        if (Room.Children.Count == 0) Build();
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var (at, far) = Layout();
        for (int i = 0; i < 8; i++)
        {
            if (dots[i] == null) continue;
            double rad = at[i] * Math.PI / 180, r = 120 * far[i];
            Canvas.SetLeft(dots[i], 140 + Math.Sin(rad) * r);
            Canvas.SetTop(dots[i], 140 - Math.Cos(rad) * r);
            dots[i].Background = On.IsOn ? accent : new SolidColorBrush(Colors.Gray);
            dots[i].Opacity = held < 0 || held == i ? 1 : .3;
        }
    }

    void Move()
    {
        Draw();
        if (fx == null) return;
        var (at, far) = Layout();
        fx.At = at.Select(v => (float)v).ToArray();
        fx.Far = far.Select(v => (float)v).ToArray();
        fx.Focus = held;
    }

    void Grab(object s, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Room).Position;
        held = -1;
        if (!Manual.IsOn) return;
        double best = 30;
        for (int i = 0; i < 8; i++)
        {
            if (dots[i] == null) continue;
            double d = Math.Sqrt(Math.Pow(p.X - Canvas.GetLeft(dots[i]) - 20, 2) + Math.Pow(p.Y - Canvas.GetTop(dots[i]) - 20, 2));
            if (d < best) { best = d; held = i; }
        }
        if (held < 0) return;
        Room.CapturePointer(e.Pointer);
        Move();
    }

    void Drag(object s, PointerRoutedEventArgs e)
    {
        if (held < 0) return;
        var p = e.GetCurrentPoint(Room).Position;
        double x = p.X - 160, y = p.Y - 160;
        angle[held] = Math.Atan2(x, -y) * 180 / Math.PI;
        dist[held] = Math.Clamp(Math.Sqrt(x * x + y * y) / 120, .5, 1.15);
        Move();
    }

    void Release(object s, PointerRoutedEventArgs e)
    {
        if (held < 0) return;
        held = -1;
        Room.ReleasePointerCapture(e.Pointer);
        Move(); Save();
    }

    void ResetSpeakers(object s, RoutedEventArgs e)
    {
        angle = Home.ToArray(); dist = Enumerable.Repeat(1.0, 8).ToArray();
        Move(); Save();
    }
}
