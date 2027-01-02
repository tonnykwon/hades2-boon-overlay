using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace BoonOverlay
{
    /// <summary>Transparent overlay that passes mouse clicks through to the game.</summary>
    public sealed class OverlayWindow : Window
    {
        readonly Canvas canvas = new Canvas { Width = 1920, Height = 1080 }, notice = new Canvas { Width = 1920, Height = 1080 }, plan = new Canvas { Width = 1920, Height = 1080 };
        readonly System.Windows.Threading.DispatcherTimer hide = new System.Windows.Threading.DispatcherTimer();

        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false; Title = "BoonOverlay"; Left = Top = -10000; Width = Height = 10;
            var layers = new Grid();
            layers.Children.Add(canvas); layers.Children.Add(plan); layers.Children.Add(notice);
            Content = new Viewbox { Child = layers, Stretch = Stretch.Uniform };
            hide.Tick += (s, e) => { hide.Stop(); notice.Children.Clear(); };
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                // Pass through clicks, stay out of Alt+Tab, and leave keyboard focus in the game.
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
            };
        }

        System.Drawing.Rectangle placed;
        public void Place(System.Drawing.Rectangle game)
        {
            placed = game;
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), game.X, game.Y, game.Width, game.Height, 0x10);
        }
        /// <summary>Follow the game window when it moves or resizes.</summary>
        public void Follow(System.Drawing.Rectangle game) { if (game != placed && game.Width >= 640 && game.Height >= 360) Place(game); }

        public void Clear() => canvas.Children.Clear();
        /// <summary>Let the game's own tooltip show through the card advice.</summary>
        public void Fade(bool on) { double to = on ? .08 : 1; if (canvas.Opacity != to) canvas.Opacity = to; }

        // Three tiles must fit beside the wider English row labels.
        static int TextTile => L.Code == L.English ? 103 : 110;
        public const int PlanLeft = 1055;
        public bool PlanOpen => plan.Children.Count > 0;
        public void ClosePlan() => plan.Children.Clear();
        public void HidePlan(bool on) => plan.Visibility = on ? Visibility.Hidden : Visibility.Visible;

        /// <summary>Display the build plan for the run.</summary>
        internal void ShowPlan(PlanView v, string footer)
        {
            ClosePlan(); Clear();
            Color gold = Color.FromRgb(255, 214, 49), soft = Color.FromRgb(232, 232, 232), dim = Color.FromRgb(170, 170, 170), green = Color.FromRgb(130, 220, 140);
            var p = new StackPanel();
            void Row(string head, string body, Color c)
            {
                if (string.IsNullOrEmpty(body)) return;
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var h = Text(head, 18, dim, false); h.Width = L.Code == L.English ? 84 : 62; DockPanel.SetDock(h, Dock.Left);
                row.Children.Add(h); row.Children.Add(Text(body, 18, c, false)); p.Children.Add(row);
            }
            p.Children.Add(Text(v.Title, 24, gold, true));
            p.Children.Add(Text(v.Plan.style, 19, Colors.White, true));
            if (!v.InRun) Row(L.Get("plan.first"), v.Plan.start, soft);
            else p.Children.Add(Text(L.Get("live.guideRank"), 16, soft, false));
            p.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), Margin = new Thickness(0, 9, 0, 3) });
            if (!string.IsNullOrEmpty(v.EnvironmentSummary)) Row(L.Get("plan.area"), v.EnvironmentSummary, soft);
            foreach (var s in v.Slots)
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var h = Text(s.Name, 18, dim, false); h.Width = L.Code == L.English ? 82 : 50; h.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(h, Dock.Left);
                var icons = new WrapPanel();
                if (s.Owned != null)
                {
                    icons.Children.Add(Tile(s.Owned, "✓ " + Advisor.God(s.Owned), 42, 90, 13, green));
                    var rank = GameIds.Grades.Contains(s.Rarity) ? GameIds.Grade(s.Rarity) : "";
                    var say = Text((rank + (s.Level > 1 ? L.Format("slot.level", s.Level) : "")).Trim() + (s.Better.Length == 0 ? "" : L.Get("slot.replace")), 13, s.Better.Length == 0 ? dim : gold, false);
                    say.Width = 80; say.VerticalAlignment = VerticalAlignment.Center; icons.Children.Add(say);
                    foreach (var id in s.Better.Take(3)) icons.Children.Add(Tile(id, Advisor.God(id), 27, 50, 10, soft));
                }
                else
                {
                    if (s.Spare)
                    {
                        var skip = Text(L.Get("slot.spare"), 13, dim, false);
                        skip.Width = 80; skip.VerticalAlignment = VerticalAlignment.Center; icons.Children.Add(skip);
                    }
                    foreach (var id in s.Top) icons.Children.Add(Tile(id, Advisor.God(id), s.Spare ? 27 : 42, 54, 11, s.Spare ? dim : soft));
                    foreach (var id in s.Next.Take(Math.Max(0, 6 - s.Top.Length))) icons.Children.Add(Tile(id, Advisor.God(id), 27, 58, 10, dim));
                }
                row.Children.Add(h); row.Children.Add(icons); p.Children.Add(row);
            }
            if (v.InRun) p.Children.Add(Text(L.Get("live.guide"), 15, dim, true));
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var h = Text(L.Get("plan.hammer"), 18, dim, false); h.Width = L.Code == L.English ? 82 : 50; h.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(h, Dock.Left);
                var icons = new WrapPanel();
                foreach (var id in v.Hammers)
                {
                    var tile = (StackPanel)Tile(id, (v.Owned.Contains(id) ? "✓ " : "") + v.Name(id), 42, TextTile, 13, v.Owned.Contains(id) ? green : soft);
                    var what = Text(v.HammerWhy[id], 12, dim, false); what.TextAlignment = TextAlignment.Center;
                    tile.VerticalAlignment = VerticalAlignment.Top; tile.Children.Add(what); icons.Children.Add(tile);
                }
                row.Children.Add(h); row.Children.Add(icons); p.Children.Add(row);
            }
            if (v.Keepsakes.Count > 0)
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var h = Text(v.InRun ? L.Get("plan.nextKeepsake") : L.Get("plan.keepsake"), 15, dim, false); h.Width = L.Code == L.English ? 82 : 50; h.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(h, Dock.Left);
                var icons = new WrapPanel();
                foreach (var k in v.Keepsakes)
                {
                    var tile = (StackPanel)Tile(k.id, (v.Held == k.id ? "✓ " : "") + v.Name(k.id), 42, TextTile, 13, v.Held == k.id ? green : soft);
                    var what = Text((k.kind == "God" ? "" : L.Get("kind." + k.kind) + ": ") + k.why, 12, dim, false); what.TextAlignment = TextAlignment.Center;
                    tile.VerticalAlignment = VerticalAlignment.Top; tile.Children.Add(what); icons.Children.Add(tile);
                }
                row.Children.Add(h); row.Children.Add(icons); p.Children.Add(row);
            }
            Row(L.Get("plan.avoid"), string.Join(", ", v.Avoid.Select(v.Name)), Color.FromRgb(255, 120, 120));
            p.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), Margin = new Thickness(0, 9, 0, 3) });
            if (!v.InRun) Row(L.Get("plan.tip"), v.Plan.tip, soft);
            var foot = Text((v.Note == "" ? "" : v.Note + "\n") + L.Format("plan.saved", v.SavedAt, DateTime.Now) + footer, 15, dim, false); foot.Margin = new Thickness(0, 9, 0, 0);
            p.Children.Add(foot);
            Put(p, gold, 160, plan, 1470, 424);
            if (v.Cards != null) ShowCards(v, gold, soft, dim, green);
        }

        void ShowCards(PlanView v, Color gold, Color soft, Color dim, Color green)
        {
            var c = v.Cards; var p = new StackPanel();
            p.Children.Add(Text(L.Get("arcana.title"), 24, gold, true));
            p.Children.Add(Text(c.Add.Count == 0 && c.Remove.Count == 0 ? L.Get("arcana.ok") : L.Format("arcana.grasp", c.Used, c.Limit), 15, dim, false));
            var cards = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var id in c.Pick) cards.Children.Add(Tile(id, v.Name(id), 100, 73, 13, c.Add.Contains(id) ? gold : green, true));
            p.Children.Add(cards);
            // CloseMetaUpgradeCardScreen in MetaUpgradeCardScreenLogic.lua saves changes when the Arcana panel closes.
            var when = Text(L.Get("arcana.refresh"), 14, gold, false); when.Margin = new Thickness(0, 2, 0, 2); p.Children.Add(when);
            foreach (var id in c.Add.Take(5))
            {
                var t = Text(L.Get("arcana.add") + v.Name(id) + ": " + v.Why[id], 16, soft, false); t.Margin = new Thickness(0, 5, 0, 0); p.Children.Add(t);
            }
            if (c.Remove.Count > 0)
            {
                var t = Text(L.Get("arcana.remove") + string.Join(", ", c.Remove.Select(v.Name)), 16, Color.FromRgb(255, 140, 140), false); t.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(t);
            }
            Put(p, gold, 160, plan, PlanLeft);
        }

        // Place the label below the icon. Show just the label if the asset is missing.
        static UIElement Tile(string id, string name, double height, double width, double font, Color color, bool frame = false)
        {
            var s = new StackPanel { Width = width, Margin = new Thickness(0, 0, 0, frame ? 6 : 0), VerticalAlignment = frame ? VerticalAlignment.Top : VerticalAlignment.Bottom };
            var art = Art.Get(id);
            if (art != null)
            {
                UIElement image = new Image { Source = art, Height = height, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                if (frame) image = new Border { Child = image, BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Center };
                s.Children.Add(image);
            }
            var t = Text(name, art != null ? font : 15, color, false);
            t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; s.Children.Add(t);
            return s;
        }

        /// <summary>Briefly show a status message in the upper-right corner.</summary>
        internal bool NoticeOpen => notice.Children.Count > 0;
        public void ClearNotice() { hide.Stop(); notice.Children.Clear(); }
        public void Notice(string title, string body, int seconds)
        {
            notice.Children.Clear();
            var text = new StackPanel();
            text.Children.Add(Text(title, 24, Color.FromRgb(255, 214, 49), true));
            if (body != "") text.Children.Add(Text(body, 18, Color.FromRgb(232, 232, 232), false));
            Put(text, Color.FromRgb(255, 214, 49), 60, notice);
            hide.Stop(); hide.Interval = TimeSpan.FromSeconds(seconds); hide.Start();
        }

        public void Draw(IList<Advice> advice, string note, bool hex = false)
        {
            Clear();
            int first = hex ? CardReader.HexTop : CardReader.CardTop, step = hex ? CardReader.HexStep : CardReader.CardStep;
            for (int i = 0; i < advice.Count; i++)
            {
                var a = advice[i];
                if (a == null) continue;
                var color = a.Tone == Tone.Top ? Color.FromRgb(255, 214, 49) : a.Tone == Tone.Bad ? Color.FromRgb(255, 96, 96)
                    : a.Tone == Tone.Dim ? Color.FromRgb(165, 165, 165) : Colors.White;
                var text = new StackPanel();
                text.Children.Add(Text(a.Label, a.Tone == Tone.Dim ? 20 : 22, color, true));
                if (!string.IsNullOrEmpty(a.Damage)) text.Children.Add(Text(a.Damage, 18, Color.FromRgb(255, 190, 120), false));
                if (a.Reason != "") text.Children.Add(Text(a.Reason, 19, Color.FromRgb(232, 232, 232), false));
                if (!string.IsNullOrEmpty(a.Tip))
                    text.Children.Add(Text(L.Format("live.tip", a.Tip), 16, Color.FromRgb(184, 203, 211), false));
                Put(text, color, first + i * step - 62, maxHeight: step - 10);
            }
            if (!string.IsNullOrEmpty(note)) Put(Text(note, 16, Color.FromRgb(200, 200, 200), false), Colors.Gray, first - 135, maxHeight: 65);
        }

        void Put(UIElement child, Color edge, double top, Canvas on = null, double left = 1490, double width = 400, double maxHeight = double.PositiveInfinity)
        {
            var box = new Border { Child = child, Width = width, Padding = new Thickness(14, 8, 14, 10), CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(180, 14, 16, 22)), BorderBrush = new SolidColorBrush(edge), BorderThickness = new Thickness(4, 0, 0, 0) };
            // Scale long content to keep it on screen.
            box.Measure(new Size(width, double.PositiveInfinity));
            double room = Math.Min(maxHeight, 1080 - top - 12);
            if (box.DesiredSize.Height > room) { double k = room / box.DesiredSize.Height; box.LayoutTransform = new ScaleTransform(k, k); left += width * (1 - k); }
            Canvas.SetLeft(box, left); Canvas.SetTop(box, top);
            (on ?? canvas).Children.Add(box);
        }

        // Keep Korean words together by inserting word joiners between syllables.
        static string Keep(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\S)(?=\S)", "\u2060");

        static TextBlock Text(string s, double size, Color c, bool bold) => new TextBlock { Text = Keep(s), FontSize = size,
            Foreground = new SolidColorBrush(c), FontFamily = new FontFamily("Malgun Gothic"), TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
    }
}
