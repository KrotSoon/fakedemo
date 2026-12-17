using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

sealed class FactionPreview
{
    internal sealed class Card
    {
        public string name { get; set; } = "";
        public string portrait { get; set; } = "";
    }
    public double x { get; set; }
    public double y { get; set; }
    public double w { get; set; }
    public double h { get; set; }
    public string title { get; set; } = "";
    public int capacity { get; set; }
    public Card[] cards { get; set; } = Array.Empty<Card>();
}

sealed class FactionPreviewWindow : Form
{
    readonly Dictionary<string, Image> _images = new(StringComparer.OrdinalIgnoreCase);
    FactionPreview? _content;
    Rectangle _anchor;
    string _assets = "";
    int _columns, _tile, _capacity;
    const int Gap = 7;

    public FactionPreviewWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        Opacity = 0.99; // initialise the layered window; otherwise Windows may not paint it
        Text = "FakeDemo: faction preview";
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(20, 26, 35);
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x00080000; // no activate, tool, transparent, layered
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
        if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
        base.WndProc(ref m);
    }

    internal static (Rectangle Bounds, int Columns, int Tile) PlanLayout(Rectangle work, Rectangle anchor, Rectangle[] occupied, int count)
    {
        const int pad = 8, head = 27;
        var blocks = occupied.Concat(new[] { anchor }).Distinct().ToArray();
        (Rectangle Bounds, int Columns, int Tile) fallback = default;
        long fallbackOverlap = long.MaxValue, fallbackScore = long.MaxValue;
        for (int tile = 94; tile >= 26; tile -= 4)
        {
            long bestScore = long.MaxValue;
            (Rectangle Bounds, int Columns, int Tile) best = default;
            for (int c = 1; c <= Math.Min(count, 13); c++)
            {
                var width = pad * 2 + c * tile;
                var height = head + pad + ((count + c - 1) / c) * (tile * 8 / 10);
                if (width > work.Width || height > work.Height) continue;
                int X(int x) => Math.Max(work.Left, Math.Min(work.Right - width, x));
                int Y(int y) => Math.Max(work.Top, Math.Min(work.Bottom - height, y));
                var xs = blocks.SelectMany(r => new[] { r.Left - width - Gap, r.Right + Gap })
                    .Concat(new[] { anchor.Left, work.Left, work.Right - width }).Select(X).Distinct();
                var ys = blocks.SelectMany(r => new[] { r.Top - height - Gap, r.Bottom + Gap })
                    .Concat(new[] { anchor.Top, work.Top, work.Bottom - height }).Select(Y).Distinct().ToArray();
                foreach (var x in xs) foreach (var y in ys)
                {
                    var r = new Rectangle(x, y, width, height);
                    long overlap = 0;
                    foreach (var block in blocks)
                    {
                        var hit = Rectangle.Intersect(block, r);
                        overlap += (long)hit.Width * hit.Height * (block == anchor ? 10 : 1);
                    }
                    var side = x >= anchor.Right ? 0 : r.Right <= anchor.Left ? 80 : 155;
                    var distance = x >= anchor.Right ? x - anchor.Right : r.Right <= anchor.Left ? anchor.Left - r.Right : Math.Abs(x - anchor.Left);
                    var score = (long)side + distance + 2 * Math.Abs(anchor.Top - y) + 2 * Math.Abs((count + c - 1) / c - c);
                    if (overlap == 0 && score < bestScore) { best = (r, c, tile); bestScore = score; }
                    if (overlap < fallbackOverlap || overlap == fallbackOverlap && score + (94 - tile) * 12 < fallbackScore)
                    {
                        fallback = (r, c, tile);
                        fallbackOverlap = overlap;
                        fallbackScore = score + (94 - tile) * 12;
                    }
                }
            }
            if (best.Tile > 0) return best;
        }
        return fallback;
    }

    public void Open(Form owner, Rectangle anchor, Rectangle[] occupied, FactionPreview content, string assets)
    {
        var count = Math.Max(content.capacity, content.cards.Length);
        if (!Visible || anchor != _anchor || count != _capacity)
        {
            var work = Screen.FromRectangle(anchor).WorkingArea;
            var layout = PlanLayout(work, anchor, occupied, count);
            if (layout.Tile == 0) { Hide(); return; }
            _anchor = anchor;
            _capacity = count;
            _columns = layout.Columns;
            _tile = layout.Tile;
            Bounds = layout.Bounds;
        }
        _assets = assets;
        _content = content;
        if (!Visible) Show(owner);
        Invalidate();
    }

    Image? Portrait(string key)
    {
        if (key.Length == 0) return null;
        if (_images.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var file = Image.FromFile(Path.Combine(_assets, key + ".png"));
            var copy = new Bitmap(file);
            _images[key] = copy;
            return copy;
        }
        catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is OutOfMemoryException || ex is UnauthorizedAccessException)
        { return null; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_content == null || _tile == 0) return;
        var g = e.Graphics;
        using var frame = new Pen(Color.FromArgb(79, 93, 113));
        g.DrawRectangle(frame, 0, 0, Width - 1, Height - 1);
        using var titleFont = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textFont = new Font("Segoe UI", Math.Min(12, Math.Max(7, _tile / 7)), FontStyle.Regular, GraphicsUnit.Pixel);
        using var tileBrush = new SolidBrush(Color.FromArgb(35, 44, 57));
        var heading = new Rectangle(8, 3, Width - 16, 23);
        TextRenderer.DrawText(g, _content.title, titleFont, heading, Color.FromArgb(255, 202, 97),
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var rowHeight = _tile * 8 / 10;
        for (var i = 0; i < _content.cards.Length; i++)
        {
            var card = _content.cards[i];
            var r = new Rectangle(8 + i % _columns * _tile, 27 + i / _columns * rowHeight, _tile - 4, rowHeight - 4);
            g.FillRectangle(tileBrush, r);
            var labelHeight = Math.Min(18, Math.Max(10, rowHeight / 3));
            var art = new Rectangle(r.Left + 2, r.Top + 2, r.Width - 4, r.Height - labelHeight - 2);
            if (Portrait(card.portrait) is { } img && art.Height > 0)
            {
                var scale = Math.Min((double)art.Width / img.Width, (double)art.Height / img.Height);
                var w = Math.Max(1, (int)(img.Width * scale));
                var h = Math.Max(1, (int)(img.Height * scale));
                g.DrawImage(img, art.X + (art.Width - w) / 2, art.Y + (art.Height - h) / 2, w, h);
            }
            TextRenderer.DrawText(g, card.name, textFont, new Rectangle(r.Left + 1, r.Bottom - labelHeight, r.Width - 2, labelHeight),
                Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { foreach (var img in _images.Values) img.Dispose(); _images.Clear(); }
        base.Dispose(disposing);
    }
}
