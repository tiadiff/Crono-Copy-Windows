using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace CronoCopy;

internal static class UiIcons
{
    public static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
    {
        return CreateRoundedPath(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), radius);
    }

    public static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float maxR = Math.Min(rect.Width, rect.Height) / 2f;
        float r = Math.Clamp(radius, 0.5f, Math.Max(0.5f, maxR));
        float d = r * 2f;

        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundedRect(Graphics g, Rectangle rect, int radius, Color color)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        using GraphicsPath path = CreateRoundedPath(rect, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void FillRoundedRect(Graphics g, RectangleF rect, float radius, Color color)
    {
        if (rect.Width <= 0f || rect.Height <= 0f)
            return;

        using GraphicsPath path = CreateRoundedPath(rect, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRect(Graphics g, Rectangle rect, int radius, Color color, float width)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        using GraphicsPath path = CreateRoundedPath(rect, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static void DrawSearch(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float size = Math.Min(bounds.Width, bounds.Height);
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        float r = size * 0.28f;
        float lensCx = cx - size * 0.08f;
        float lensCy = cy - size * 0.08f;

        using var pen = CreateRoundPen(color, stroke);
        g.DrawEllipse(pen, lensCx - r, lensCy - r, r * 2f, r * 2f);

        float diag = r * 0.72f;
        float handleLen = size * 0.22f;
        g.DrawLine(
            pen,
            lensCx + diag,
            lensCy + diag,
            lensCx + diag + handleLen,
            lensCy + diag + handleLen);
    }

    public static void DrawTheme(Graphics g, Rectangle bounds, AppThemeMode mode, Color color, float stroke)
    {
        float size = Math.Min(bounds.Width, bounds.Height);
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        if (mode == AppThemeMode.Dark)
        {
            // Anti-aliased minimalist crescent moon using exact intersecting circle arcs
            float r = size * 0.34f;
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(cx, cy);
                g.RotateTransform(-25f);

                using var path = new GraphicsPath();
                path.AddArc(-r, -r, r * 2f, r * 2f, 54.9f, 250.2f);
                float r2 = r * 0.82f;
                float ox = r * 0.52f;
                path.AddArc(ox - r2, -r2, r2 * 2f, r2 * 2f, 273.85f, -187.7f);
                path.CloseFigure();

                using var brush = new SolidBrush(color);
                g.FillPath(brush, path);
            }
            finally
            {
                g.Restore(state);
            }
            return;
        }

        if (mode == AppThemeMode.Light)
        {
            // Minimalist sun (center ring + 8 crisp rays)
            float innerR = size * 0.17f;
            g.DrawEllipse(pen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);

            float rayStart = size * 0.28f;
            float rayEnd = size * 0.39f;
            for (int i = 0; i < 8; i++)
            {
                double rad = i * (Math.PI / 4.0);
                float cos = (float)Math.Cos(rad);
                float sin = (float)Math.Sin(rad);
                g.DrawLine(pen, cx + cos * rayStart, cy + sin * rayStart, cx + cos * rayEnd, cy + sin * rayEnd);
            }
            return;
        }

        // System / Auto: half-filled contrast circle
        float autoR = size * 0.34f;
        RectangleF circle = new(cx - autoR, cy - autoR, autoR * 2f, autoR * 2f);
        using (var brush = new SolidBrush(color))
        {
            g.FillPie(brush, circle.X, circle.Y, circle.Width, circle.Height, 90, 180);
        }
        g.DrawEllipse(pen, circle);
    }

    public static void DrawTrash(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.36f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        // Lid line
        g.DrawLine(pen, cx - 0.85f * u, cy - 0.58f * u, cx + 0.85f * u, cy - 0.58f * u);
        // Handle arch
        g.DrawLine(pen, cx - 0.34f * u, cy - 0.58f * u, cx - 0.28f * u, cy - 0.90f * u);
        g.DrawLine(pen, cx - 0.28f * u, cy - 0.90f * u, cx + 0.28f * u, cy - 0.90f * u);
        g.DrawLine(pen, cx + 0.28f * u, cy - 0.90f * u, cx + 0.34f * u, cy - 0.58f * u);

        // Bin outline (slightly tapered)
        PointF[] bin =
        {
            new(cx - 0.65f * u, cy - 0.56f * u),
            new(cx - 0.54f * u, cy + 0.88f * u),
            new(cx + 0.54f * u, cy + 0.88f * u),
            new(cx + 0.65f * u, cy - 0.56f * u)
        };
        g.DrawLines(pen, bin);

        // Two delicate inner ribs
        g.DrawLine(pen, cx - 0.22f * u, cy - 0.22f * u, cx - 0.18f * u, cy + 0.54f * u);
        g.DrawLine(pen, cx + 0.22f * u, cy - 0.22f * u, cx + 0.18f * u, cy + 0.54f * u);
    }

    public static void DrawClose(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float half = Math.Min(bounds.Width, bounds.Height) * 0.24f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        g.DrawLine(pen, cx - half, cy - half, cx + half, cy + half);
        g.DrawLine(pen, cx + half, cy - half, cx - half, cy + half);
    }

    public static void DrawPushpin(Graphics g, Rectangle bounds, Color color, bool filled, float stroke)
    {
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;
        float u = Math.Min(bounds.Width, bounds.Height) * 0.32f;

        PointF[] body =
        {
            new(cx - 0.56f * u, cy - 0.86f * u),
            new(cx + 0.56f * u, cy - 0.86f * u),
            new(cx + 0.40f * u, cy - 0.50f * u),
            new(cx + 0.44f * u, cy - 0.04f * u),
            new(cx + 0.82f * u, cy + 0.24f * u),
            new(cx - 0.82f * u, cy + 0.24f * u),
            new(cx - 0.44f * u, cy - 0.04f * u),
            new(cx - 0.40f * u, cy - 0.50f * u)
        };

        if (filled)
        {
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, body);
        }
        else
        {
            using var outlinePen = CreateRoundPen(color, Math.Max(1.1f, stroke * 0.9f));
            g.DrawPolygon(outlinePen, body);
        }

        using var needlePen = CreateRoundPen(color, stroke);
        g.DrawLine(needlePen, cx, cy + 0.24f * u, cx, cy + 0.94f * u);
    }

    public static void DrawExpand(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.28f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        // Top-right corner
        g.DrawLine(pen, cx + 0.15f * u, cy - 0.15f * u, cx + 0.95f * u, cy - 0.95f * u);
        g.DrawLine(pen, cx + 0.35f * u, cy - 0.95f * u, cx + 0.95f * u, cy - 0.95f * u);
        g.DrawLine(pen, cx + 0.95f * u, cy - 0.95f * u, cx + 0.95f * u, cy - 0.35f * u);

        // Bottom-left corner
        g.DrawLine(pen, cx - 0.15f * u, cy + 0.15f * u, cx - 0.95f * u, cy + 0.95f * u);
        g.DrawLine(pen, cx - 0.35f * u, cy + 0.95f * u, cx - 0.95f * u, cy + 0.95f * u);
        g.DrawLine(pen, cx - 0.95f * u, cy + 0.95f * u, cx - 0.95f * u, cy + 0.35f * u);
    }

    public static void DrawCopy(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.34f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        // Front sheet with crisp slight rounding
        var front = new RectangleF(cx - 0.18f * u, cy - 0.18f * u, 1.05f * u, 1.15f * u);
        using (GraphicsPath frontPath = CreateRoundedPath(front, Math.Max(0.8f, u * 0.22f)))
        {
            g.DrawPath(pen, frontPath);
        }

        // Back sheet peeking cleanly top-left
        g.DrawLine(pen, cx - 0.85f * u, cy + 0.42f * u, cx - 0.85f * u, cy - 0.85f * u);
        g.DrawLine(pen, cx - 0.85f * u, cy - 0.85f * u, cx + 0.38f * u, cy - 0.85f * u);
    }

    public static void DrawLink(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.34f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Open rounded corner box (bottom-left) + bold diagonal arrow (top-right)
        g.DrawLine(pen, cx - 0.10f * u, cy - 0.72f * u, cx - 0.78f * u, cy - 0.72f * u);
        g.DrawLine(pen, cx - 0.78f * u, cy - 0.72f * u, cx - 0.78f * u, cy + 0.78f * u);
        g.DrawLine(pen, cx - 0.78f * u, cy + 0.78f * u, cx + 0.72f * u, cy + 0.78f * u);
        g.DrawLine(pen, cx + 0.72f * u, cy + 0.78f * u, cx + 0.72f * u, cy + 0.10f * u);

        // Diagonal arrow emerging top-right
        g.DrawLine(pen, cx - 0.16f * u, cy + 0.16f * u, cx + 0.80f * u, cy - 0.80f * u);
        g.DrawLine(pen, cx + 0.22f * u, cy - 0.80f * u, cx + 0.80f * u, cy - 0.80f * u);
        g.DrawLine(pen, cx + 0.80f * u, cy - 0.80f * u, cx + 0.80f * u, cy - 0.22f * u);
    }

    public static void DrawCode(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.36f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Left chevron <
        g.DrawLine(pen, cx - 0.26f * u, cy - 0.68f * u, cx - 0.92f * u, cy);
        g.DrawLine(pen, cx - 0.92f * u, cy, cx - 0.26f * u, cy + 0.68f * u);
        // Right chevron >
        g.DrawLine(pen, cx + 0.26f * u, cy - 0.68f * u, cx + 0.92f * u, cy);
        g.DrawLine(pen, cx + 0.92f * u, cy, cx + 0.26f * u, cy + 0.68f * u);
    }

    public static void DrawJsonBraces(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.36f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        // Left brace {
        PointF[] leftBrace =
        {
            new(cx - 0.25f * u, cy - 0.78f * u),
            new(cx - 0.56f * u, cy - 0.78f * u),
            new(cx - 0.56f * u, cy - 0.18f * u),
            new(cx - 0.86f * u, cy),
            new(cx - 0.56f * u, cy + 0.18f * u),
            new(cx - 0.56f * u, cy + 0.78f * u),
            new(cx - 0.25f * u, cy + 0.78f * u)
        };
        g.DrawLines(pen, leftBrace);

        // Right brace }
        PointF[] rightBrace =
        {
            new(cx + 0.25f * u, cy - 0.78f * u),
            new(cx + 0.56f * u, cy - 0.78f * u),
            new(cx + 0.56f * u, cy - 0.18f * u),
            new(cx + 0.86f * u, cy),
            new(cx + 0.56f * u, cy + 0.18f * u),
            new(cx + 0.56f * u, cy + 0.78f * u),
            new(cx + 0.25f * u, cy + 0.78f * u)
        };
        g.DrawLines(pen, rightBrace);
    }

    public static void DrawMultiLine(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        g.DrawLine(pen, cx - 0.82f * u, cy - 0.58f * u, cx + 0.82f * u, cy - 0.58f * u);
        g.DrawLine(pen, cx - 0.82f * u, cy, cx + 0.82f * u, cy);
        g.DrawLine(pen, cx - 0.82f * u, cy + 0.58f * u, cx + 0.26f * u, cy + 0.58f * u);
    }

    public static void DrawTextT(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Classic crisp 'T' glyph with subtle top ticks and base serif
        g.DrawLine(pen, cx - 0.74f * u, cy - 0.68f * u, cx + 0.74f * u, cy - 0.68f * u);
        g.DrawLine(pen, cx - 0.74f * u, cy - 0.68f * u, cx - 0.74f * u, cy - 0.42f * u);
        g.DrawLine(pen, cx + 0.74f * u, cy - 0.68f * u, cx + 0.74f * u, cy - 0.42f * u);
        g.DrawLine(pen, cx, cy - 0.68f * u, cx, cy + 0.72f * u);
        g.DrawLine(pen, cx - 0.34f * u, cy + 0.72f * u, cx + 0.34f * u, cy + 0.72f * u);
    }

    public static void DrawEmail(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        var env = new RectangleF(cx - 0.90f * u, cy - 0.62f * u, 1.80f * u, 1.24f * u);
        using (GraphicsPath path = CreateRoundedPath(env, Math.Max(1f, u * 0.20f)))
        {
            g.DrawPath(pen, path);
        }

        // Envelope V-flap
        g.DrawLine(pen, env.Left + 0.14f * u, env.Top + 0.16f * u, cx, cy + 0.10f * u);
        g.DrawLine(pen, cx, cy + 0.10f * u, env.Right - 0.14f * u, env.Top + 0.16f * u);
    }

    public static void DrawFolder(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        PointF[] folder =
        {
            new(cx - 0.88f * u, cy - 0.64f * u),
            new(cx - 0.24f * u, cy - 0.64f * u),
            new(cx - 0.04f * u, cy - 0.38f * u),
            new(cx + 0.88f * u, cy - 0.38f * u),
            new(cx + 0.88f * u, cy + 0.68f * u),
            new(cx - 0.88f * u, cy + 0.68f * u),
            new(cx - 0.88f * u, cy - 0.64f * u)
        };
        g.DrawLines(pen, folder);
    }

    public static void DrawTerminal(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Prompt chevron >
        g.DrawLine(pen, cx - 0.82f * u, cy - 0.56f * u, cx - 0.14f * u, cy);
        g.DrawLine(pen, cx - 0.14f * u, cy, cx - 0.82f * u, cy + 0.56f * u);
        // Underscore cursor _
        g.DrawLine(pen, cx + 0.08f * u, cy + 0.56f * u, cx + 0.86f * u, cy + 0.56f * u);
    }

    public static void DrawDatabase(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        float rx = 0.78f * u;
        float ry = 0.28f * u;
        float topY = cy - 0.54f * u;
        float midY = cy;
        float botY = cy + 0.54f * u;

        // Top ellipse
        g.DrawEllipse(pen, cx - rx, topY - ry, rx * 2f, ry * 2f);
        // Vertical sides
        g.DrawLine(pen, cx - rx, topY, cx - rx, botY);
        g.DrawLine(pen, cx + rx, topY, cx + rx, botY);
        // Middle and bottom curved bands
        g.DrawArc(pen, cx - rx, midY - ry, rx * 2f, ry * 2f, 0, 180);
        g.DrawArc(pen, cx - rx, botY - ry, rx * 2f, ry * 2f, 0, 180);
    }

    public static void DrawMarkupTag(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.36f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Left <
        g.DrawLine(pen, cx - 0.44f * u, cy - 0.52f * u, cx - 0.96f * u, cy);
        g.DrawLine(pen, cx - 0.96f * u, cy, cx - 0.44f * u, cy + 0.52f * u);
        // Center slash /
        g.DrawLine(pen, cx + 0.16f * u, cy - 0.70f * u, cx - 0.16f * u, cy + 0.70f * u);
        // Right >
        g.DrawLine(pen, cx + 0.44f * u, cy - 0.52f * u, cx + 0.96f * u, cy);
        g.DrawLine(pen, cx + 0.96f * u, cy, cx + 0.44f * u, cy + 0.52f * u);
    }

    public static void DrawKey(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Key ring (left)
        float r = 0.42f * u;
        g.DrawEllipse(pen, cx - 0.88f * u, cy - r, r * 2f, r * 2f);
        // Shaft (right)
        float shaftStart = cx - 0.88f * u + r * 2f;
        g.DrawLine(pen, shaftStart, cy, cx + 0.88f * u, cy);
        // Two key teeth pointing down
        g.DrawLine(pen, cx + 0.44f * u, cy, cx + 0.44f * u, cy + 0.42f * u);
        g.DrawLine(pen, cx + 0.84f * u, cy, cx + 0.84f * u, cy + 0.34f * u);
    }

    public static void DrawNetwork(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.35f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        float r = 0.82f * u;
        // Globe ring + vertical meridian + horizontal equator
        g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
        g.DrawEllipse(pen, cx - r * 0.45f, cy - r, r * 0.90f, r * 2f);
        g.DrawLine(pen, cx - r, cy, cx + r, cy);
    }

    public static void DrawCheck(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.30f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        g.DrawLine(pen, cx - 0.78f * u, cy + 0.04f * u, cx - 0.20f * u, cy + 0.62f * u);
        g.DrawLine(pen, cx - 0.20f * u, cy + 0.62f * u, cx + 0.82f * u, cy - 0.56f * u);
    }

    public static void DrawEmptyClipboard(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.36f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);

        var board = new RectangleF(cx - 0.78f * u, cy - 0.78f * u, 1.56f * u, 1.78f * u);
        using (GraphicsPath boardPath = CreateRoundedPath(board, u * 0.22f))
        {
            g.DrawPath(pen, boardPath);
        }

        var clip = new RectangleF(cx - 0.36f * u, cy - 1.00f * u, 0.72f * u, 0.36f * u);
        using (GraphicsPath clipPath = CreateRoundedPath(clip, u * 0.12f))
        {
            g.DrawPath(pen, clipPath);
        }

        g.DrawLine(pen, cx - 0.38f * u, cy - 0.10f * u, cx + 0.38f * u, cy - 0.10f * u);
        g.DrawLine(pen, cx - 0.38f * u, cy + 0.30f * u, cx + 0.18f * u, cy + 0.30f * u);
    }

    public static void DrawImageGlyph(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.34f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        var frame = new RectangleF(cx - 0.90f * u, cy - 0.72f * u, 1.80f * u, 1.44f * u);
        using (GraphicsPath framePath = CreateRoundedPath(frame, Math.Max(1f, u * 0.22f)))
        {
            g.DrawPath(pen, framePath);
        }

        // Subtle mountain line
        PointF[] hills =
        {
            new(frame.Left + 0.20f * u, frame.Bottom - 0.25f * u),
            new(cx - 0.12f * u, cy - 0.05f * u),
            new(cx + 0.22f * u, cy + 0.28f * u),
            new(cx + 0.45f * u, cy + 0.05f * u),
            new(frame.Right - 0.18f * u, frame.Bottom - 0.25f * u)
        };
        g.DrawLines(pen, hills);

        // Sun dot
        using var brush = new SolidBrush(color);
        float dot = Math.Max(2f, u * 0.26f);
        g.FillEllipse(brush, frame.Right - 0.54f * u, frame.Top + 0.22f * u, dot, dot);
    }

    public static void DrawSave(Graphics g, Rectangle bounds, Color color, float stroke)
    {
        float u = Math.Min(bounds.Width, bounds.Height) * 0.32f;
        float cx = bounds.Left + bounds.Width / 2f;
        float cy = bounds.Top + bounds.Height / 2f;

        using var pen = CreateRoundPen(color, stroke);
        // Downward arrow
        g.DrawLine(pen, cx, cy - 0.80f * u, cx, cy + 0.32f * u);
        g.DrawLine(pen, cx - 0.42f * u, cy - 0.08f * u, cx, cy + 0.34f * u);
        g.DrawLine(pen, cx + 0.42f * u, cy - 0.08f * u, cx, cy + 0.34f * u);
        // Base tray
        PointF[] tray =
        {
            new(cx - 0.82f * u, cy + 0.42f * u),
            new(cx - 0.82f * u, cy + 0.80f * u),
            new(cx + 0.82f * u, cy + 0.80f * u),
            new(cx + 0.82f * u, cy + 0.42f * u)
        };
        g.DrawLines(pen, tray);
    }

    private static Pen CreateRoundPen(Color color, float width)
    {
        return new Pen(color, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
    }
}
