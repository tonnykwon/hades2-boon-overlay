using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace BoonOverlay
{
    /// <summary>
    /// Read the three boon titles and rarities using 1920x1080 coordinates from UpgradeChoiceData.lua and UpgradeChoiceLogic.lua.
    /// End the capture at x=1047, before the plan panel at x=1055, to avoid reading our own overlay.
    /// Card centers start at y=350 and repeat every 256 pixels. Titles start at x=535, 60 pixels above center.
    /// </summary>
    public sealed class CardReader
    {
        public const int CardTop = 350, CardStep = 256;
        /// <summary>StartY and SpacerY in SpellScreenData.lua. Selene's hexes use the same cards at different heights.</summary>
        public const int HexTop = 300, HexStep = 240;
        const int Left = 522, Width = 525, Height = 48, Pad = 24;
        // Try several shrink and zoom factors. Downsampling before enlargement can help OCR read blurred glyphs.
        static readonly (float shrink, float zoom)[] Tries = { (0.667f, 1.5f), (0.667f, 1f), (0.667f, 2f), (0.5f, 1.5f), (0.5f, 1.25f), (0.8f, 2f), (0.5f, 2f), (0.6f, 1.25f), (1f, 1.5f) };
        readonly Lazy<OcrEngine> ocr = new Lazy<OcrEngine>(() =>
            OcrEngine.TryCreateFromLanguage(new Language(L.Code == L.English ? "en-US" : "ko"))
            ?? OcrEngine.AvailableRecognizerLanguages.Where(lang => lang.LanguageTag.Split('-')[0] == L.Code)
                .Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(engine => engine != null)
            // The Korean recognizer also reads Latin letters, so English works without another language pack.
            ?? (L.Code == L.English ? OcrEngine.TryCreateFromLanguage(new Language("ko")) : null)
            ?? throw new InvalidOperationException(L.Get("ocr.missing")));
        /// <summary>Peak brightness in the last capture, from 0 to 255.</summary>
        public int Brightness { get; private set; }
        string lastText; Card[] lastCards;


        /// <summary>Map 1920x1080 coordinates to the game window, keeping the center fixed across aspect ratios.</summary>
        public static RectangleF Map(Size view, float x, float y, float w, float h)
        {
            float k = Scale(view);
            return new RectangleF(view.Width / 2f + (x - 960) * k, view.Height / 2f + (y - 540) * k, w * k, h * k);
        }
        public static float Scale(Size view) => Math.Min(view.Width / 1920f, view.Height / 1080f);

        public static Rectangle Strip(Size view, int card, bool hex = false) =>
            Rectangle.Round(Map(view, Left, (hex ? HexTop : CardTop) - 60 + card * (hex ? HexStep : CardStep) - Height / 2f, Width, Height));

        /// <summary>Whether a point inside the game window is over one of the three cards. The game opens its keyword tooltips from there.</summary>
        public static bool OverCard(Size view, Point at, bool hex) =>
            Map(view, 430, hex ? HexTop - HexStep / 2 : CardTop - CardStep / 2, 1020, 3 * (hex ? HexStep : CardStep)).Contains(at);

        public sealed class Card { public string Text = "", Id, Rarity; public double Score; }

        // A Pom preview shows either a target level or an explicit increase. Ignore stale or ambiguous OCR.
        // Windows OCR may read the arrow as a long dash plus a second glyph between two level labels.
        const string LevelLabel = @"(?:Lv\.?|Level|[0-9]{1,3}\s*레\s*벨)";
        static readonly Regex PomPreview = new Regex(
            @"(?:(?:\b(?:Lv\.?|Level)\s*(?<from>[0-9]{1,3}))|(?:(?<!\d)(?<from>[0-9]{1,3})\s*레\s*벨))" +
            @"\s*(?:(?<plus>[+＋])|[-=]*[>›»→➜➡▶]|(?:[—–-]\s*[+y]?\s*)?(?=" + LevelLabel + @"))" +
            @"\s*(?:(?:Lv\.?|Level)\s*)?(?<value>[0-9]{1,3})(?:\s*(?:레\s*벨|levels?))?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static int? PomLevel(string title, int current)
        {
            var m = PomPreview.Match(title ?? "");
            if (!m.Success || current < 1 || int.Parse(m.Groups["from"].Value) != current) return null;
            int n = int.Parse(m.Groups["value"].Value);
            int target = m.Groups["plus"].Success ? current + n : n;
            return target > current ? target : (int?)null;
        }

        internal static string ReadGrade(string text)
        {
            var normalized = new string((text ?? "").Where(char.IsLetter).ToArray());
            return GameIds.Grades.FirstOrDefault(g =>
                string.Equals(normalized, GameIds.Grade(g), StringComparison.OrdinalIgnoreCase));
        }

        // ColorData.lua BoonPatch colors. Only use a cluster in the rightmost two characters.
        static readonly Color[] GradeColors = { Color.FromArgb(0,138,255), Color.FromArgb(157,18,255), Color.FromArgb(248,96,89) };
        internal static string FromInk(Bitmap b)
        {
            double k = (double)b.Height / Height;
            int[] votes = new int[3];
            for (int y = (int)(9*k); y < (int)(39*k); y++)
                for (int x = (int)(127*k); x < (int)(187*k); x++)
                {
                    var c = b.GetPixel(x,y);
                    for (int i = 0; i < GradeColors.Length; i++)
                    {
                        var ink = GradeColors[i];
                        int r = c.R-ink.R, g = c.G-ink.G, blue = c.B-ink.B;
                        if (r*r + g*g + blue*blue < 43*43) votes[i]++;
                    }
                }
            int most = votes.Max();
            if (most < Math.Max(6, 15*k*k) || most < .8*votes.Sum()) return null;
            return GameIds.Grades[1 + Array.IndexOf(votes, most)];
        }

        // The right edge of RarityText is x=1365 at 1080p. Never feed the title to this classifier.
        internal string[] Grades(Size view, Action<Graphics, Rectangle, Rectangle> copy)
        {
            var images = new Bitmap[3];
            try
            {
                for (int i = 0; i < images.Length; i++)
                {
                    var from = Rectangle.Round(Map(view, 1180, CardTop + i * CardStep - 84, 195, Height));
                    images[i] = new Bitmap((int)Math.Round(Width * Scale(view)), from.Height);
                    using (var g = Graphics.FromImage(images[i])) copy(g, from, new Rectangle(Point.Empty, from.Size));
                }
                var grades = images.Select(FromInk).ToArray();
                if (grades.Any(g => g == null))
                {
                    var text = Recognize(images, 1f, 1.5f);
                    for (int i = 0; i < grades.Length; i++) grades[i] = grades[i] ?? ReadGrade(text[i]);
                }
                return grades;
            }
            finally { foreach (var image in images) image?.Dispose(); }
        }

        /// <param name="copy">Copy a region from the live game window or a saved screenshot.</param>
        public Card[] Read(Size view, Action<Graphics, Rectangle, Rectangle> copy, GameText names, bool hex = false)
        {
            var strips = Enumerable.Range(0, 3).Select(i =>
            {
                var from = Strip(view, i, hex);
                var b = new Bitmap(from.Width, from.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(b)) copy(g, from, new Rectangle(Point.Empty, from.Size));
                return b;
            }).ToArray();
            try
            {
                var cards = new[] { new Card(), new Card(), new Card() };
                // Windows OCR is sensitive to text size. Retry uncertain rows at other scales.
                for (int n = 0; n < Tries.Length; n++)
                {
                    var texts = Recognize(strips, Tries[n].shrink, Tries[n].zoom);
                    if (n == 0)
                    {
                        // Reuse the first reading while the screen stays unchanged.
                        var all = view + (hex ? "hex" : "") + string.Join("|", texts);
                        if (all == lastText)
                        {
                            if (!hex && lastCards.Any(c => c.Id != null)) SetGrades(lastCards, Grades(view, copy));
                            return lastCards;
                        }
                        lastText = all; lastCards = cards;
                    }
                    for (int i = 0; i < 3; i++)
                    {
                        if (cards[i].Text == "") cards[i].Text = texts[i].Trim();
                        var id = names.Match(texts[i], out var score);
                        if (id != null && score > cards[i].Score) { cards[i].Id = id; cards[i].Score = score; cards[i].Text = texts[i].Trim(); }
                    }
                    // Stop early if no boon title is visible, as during combat.
                    if (n == 2 && cards.All(c => c.Id == null)) break;
                    // One missing title may be an OCR miss, so try the remaining scales.
                    if (cards.All(c => c.Text == "") || cards.All(c => c.Score > 0.9)) break;
                }
                // Each boon appears at most once per offer. Discard the weaker duplicate match.
                foreach (var c in cards)
                    if (c.Id != null && cards.Any(o => o != c && o.Id == c.Id && o.Score >= c.Score)) c.Id = null;
                if (!hex && cards.Any(c => c.Id != null)) SetGrades(cards, Grades(view, copy));
                return cards;
            }
            finally { foreach (var b in strips) b.Dispose(); }
        }

        static void SetGrades(Card[] cards, string[] grades)
        {
            for (int i = 0; i < cards.Length; i++) cards[i].Rarity = grades[i];
        }

        /// <summary>Title row in the keepsake panel, relative to InfoBoxBacking at (714, 803) in KeepsakeData.lua.</summary>
        public static Rectangle KeepsakeStrip(Size view) => Rectangle.Round(Map(view, 281, 743 - Height / 2f, Width, Height));

        /// <summary>Return the highlighted keepsake, or null when the panel is absent.</summary>
        public string ReadKeepsake(Size view, Action<Graphics, Rectangle, Rectangle> copy, GameText names)
        {
            var from = KeepsakeStrip(view);
            using (var b = new Bitmap(from.Width, from.Height, PixelFormat.Format32bppArgb))
            using (var none = new Bitmap(1, 1))
            {
                using (var g = Graphics.FromImage(b)) copy(g, from, new Rectangle(Point.Empty, from.Size));
                foreach (var t in Tries.Take(4))
                {
                    var text = Recognize(new[] { b, none, none }, t.shrink, t.zoom)[0];
                    if (text.Count(char.IsLetter) < 2) { if (t.zoom == 1f) return null; continue; }
                    var id = names.Keepsake(text);
                    if (id != null) return id;
                }
                return null;
            }
        }

        string[] Recognize(Bitmap[] strips, float shrink, float zoom)
        {
            int w = (int)(Width * zoom), h = (int)(Height * zoom), step = (int)((Height + Pad) * zoom);
            using (var sheet = new Bitmap(w + 40, step * 3 + 40, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(sheet))
                {
                    g.Clear(Color.Black);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    for (int i = 0; i < 3; i++)
                        using (var small = new Bitmap((int)(Width * shrink), (int)(Height * shrink), PixelFormat.Format32bppArgb))
                        {
                            using (var sg = Graphics.FromImage(small))
                            {
                                sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                sg.DrawImage(strips[i], new Rectangle(Point.Empty, small.Size));
                            }
                            g.DrawImage(small, new Rectangle(20, 20 + i * step, w, h));
                        }
                }
                Brightness = Darken(sheet);
                var texts = new[] { "", "", "" };
                foreach (var line in ocr.Value.RecognizeAsync(ToSoftware(sheet)).AsTask().GetAwaiter().GetResult().Lines
                    .OrderBy(l => l.Words.Min(x => x.BoundingRect.X)))
                {
                    double y = line.Words.Average(x => x.BoundingRect.Y + x.BoundingRect.Height / 2);
                    int row = (int)((y - 20) / step);
                    if (row >= 0 && row < 3) texts[row] += line.Text + " ";
                }
                return texts;
            }
        }

        // Isolate bright lettering on the dark card and render it as black text on white for OCR.
        static int Darken(Bitmap b)
        {
            int top = 0;
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            var px = new byte[data.Stride * b.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
            for (int i = 0; i < px.Length; i += 4)
            {
                int v = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]));
                if (v > top) top = v;
                byte o = (byte)(255 - Math.Max(0, Math.Min(255, (v - 90) * 255 / 130)));
                px[i] = px[i + 1] = px[i + 2] = o; px[i + 3] = 255;
            }
            System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, px.Length);
            b.UnlockBits(data);
            return top;
        }

        static SoftwareBitmap ToSoftware(Bitmap b)
        {
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[b.Width * 4 * b.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
            b.UnlockBits(data);
            return SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, b.Width, b.Height);
        }
    }
}
