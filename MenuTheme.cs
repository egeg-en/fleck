using System.Drawing.Drawing2D;

namespace Fleck;

/// <summary>Modern, sade koyu sağ tık menüsü görünümü.</summary>
internal sealed class MinimalMenuRenderer : ToolStripProfessionalRenderer
{
    public MinimalMenuRenderer() : base(new MenuColors()) { RoundedEdges = true; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Color.FromArgb(24, 28, 34));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(Color.FromArgb(52, 64, 76));
        e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        using var b = new SolidBrush(Color.FromArgb(42, 62, 74));
        e.Graphics.FillRectangle(b, r);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Selected ? Color.FromArgb(240, 250, 252) : Color.FromArgb(210, 220, 228);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var p = new Pen(Color.FromArgb(48, 58, 68));
        e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        using var p = new Pen(Color.FromArgb(115, 220, 215), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(p, new[]
        {
            new PointF(r.Left + 3, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.42f, r.Bottom - 4),
            new PointF(r.Right - 2, r.Top + 4)
        });
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ImageMarginGradientBegin => Color.FromArgb(24, 28, 34);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(24, 28, 34);
        public override Color ImageMarginGradientEnd => Color.FromArgb(24, 28, 34);
    }
}
