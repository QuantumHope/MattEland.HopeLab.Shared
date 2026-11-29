using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using MattEland.HopeLab.Themes;

namespace MattEland.HopeLab.Avalonia.Settings;

/// <summary>
/// A small drawing of an app in one theme, for the theme gallery: a rail with its chosen item, a header line, two
/// cards with a pill each, a line of type in the theme's display face and four accents. Every colour and face comes
/// from that theme's own resources, made once and kept, never from the theme that is applied, so the gallery shows
/// every theme as it really looks. With <see cref="Second"/> set it draws the two themes side by side, split down the
/// middle (the "follow this device" tile: light on the left, dark on the right).
/// </summary>
public sealed class ThemeThumbnail : Control
{
    public static readonly StyledProperty<ThemeInfo?> PreviewProperty =
        AvaloniaProperty.Register<ThemeThumbnail, ThemeInfo?>(nameof(Preview));

    public static readonly StyledProperty<ThemeInfo?> SecondProperty =
        AvaloniaProperty.Register<ThemeThumbnail, ThemeInfo?>(nameof(Second));

    // Per UI thread: a theme's brushes belong to the dispatcher that made them, and drawing one from another thread throws.
    [ThreadStatic]
    private static Dictionary<ThemeInfo, IResourceProvider?>? _cache;

    static ThemeThumbnail() => AffectsRender<ThemeThumbnail>(PreviewProperty, SecondProperty);

    /// <summary>The theme drawn. (Not <c>Theme</c>, which every control already has for its control theme.)</summary>
    public ThemeInfo? Preview { get => GetValue(PreviewProperty); set => SetValue(PreviewProperty, value); }

    /// <summary>A second theme drawn over the right half, or null for one theme across the whole tile.</summary>
    public ThemeInfo? Second { get => GetValue(SecondProperty); set => SetValue(SecondProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(104, 64);

    /// <summary>A theme's resources, made on first use and kept. Null if they fail to load.</summary>
    public static IResourceProvider? ResourcesFor(ThemeInfo theme)
    {
        var cache = _cache ??= new(ReferenceEqualityComparer.Instance);
        if (!cache.TryGetValue(theme, out var dict))
        {
            try
            {
                dict = theme.CreateResources();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.Xml.XmlException or KeyNotFoundException)
            {
                dict = null;
            }

            cache[theme] = dict;
        }

        return dict;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Preview is not { } first || ResourcesFor(first) is not { } firstTokens)
        {
            return;
        }

        using (context.PushClip(new RoundedRect(bounds, 4)))
        {
            Draw(context, bounds, first, firstTokens);
            if (Second is { } second && ResourcesFor(second) is { } secondTokens)
            {
                using (context.PushClip(new Rect(bounds.Width / 2, 0, bounds.Width / 2, bounds.Height)))
                {
                    Draw(context, bounds, second, secondTokens);
                }

                context.DrawLine(new Pen(Brush(firstTokens, first, "Lab.Border.Subtle"), 1),
                    new Point(bounds.Width / 2, 0), new Point(bounds.Width / 2, bounds.Height));
            }
        }

        context.DrawRectangle(null, new Pen(Brush(firstTokens, first, "Lab.Border.Subtle"), 1), bounds.Deflate(0.5), 4, 4);
    }

    private static ThemeVariant VariantOf(ThemeInfo theme) => theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;

    private static IBrush Brush(IResourceProvider tokens, ThemeInfo theme, string key) =>
        tokens.TryGetResource(key, VariantOf(theme), out var v) && v is IBrush b ? b : Brushes.Gray;

    private static void Draw(DrawingContext ctx, Rect bounds, ThemeInfo theme, IResourceProvider tokens)
    {
        IBrush Res(string key) => Brush(tokens, theme, key);
        T Val<T>(string key, T fallback) => tokens.TryGetResource(key, VariantOf(theme), out var v) && v is T t ? t : fallback;

        ctx.FillRectangle(Res("Lab.Surface.Canvas"), bounds);

        // The rail, with its chosen item lit
        var rail = new Rect(0, 0, 18, bounds.Height);
        ctx.FillRectangle(Res("Lab.Surface.Panel"), rail);
        ctx.DrawLine(new Pen(Res("Lab.Border.Subtle"), 1), rail.TopRight, rail.BottomRight);
        ctx.DrawRectangle(Res("Lab.Wash.Selected"), null, new Rect(3, 5, 12, 7), 2, 2);
        ctx.FillRectangle(Res("Lab.Accent.Primary"), new Rect(6, 8, 6, 1.5));
        using (ctx.PushOpacity(0.8))
        {
            foreach (var y in new[] { 18.0, 26.0, 34.0 })
            {
                ctx.FillRectangle(Res("Lab.Text.Disabled"), new Rect(6, y, 6, 1.5));
            }
        }

        // The header and its rule
        ctx.FillRectangle(Res("Lab.Text.Primary"), new Rect(23, 6, 28, 2.5));
        ctx.FillRectangle(Res("Lab.Text.Secondary"), new Rect(55, 6.5, 18, 1.5));
        ctx.DrawLine(new Pen(Res("Lab.Border.Subtle"), 1), new Point(18, 13.5), new Point(bounds.Width, 13.5));

        // Two cards, each with a title, a line and a pill
        var radius = Math.Min(Val("Lab.Radius", new CornerRadius(4)).TopLeft, 4);
        string[] pills = ["Lab.Accent.Success", "Lab.Accent.Warning"];
        for (var i = 0; i < 2; i++)
        {
            var card = new Rect(23 + i * 40, 18, 36, 20);
            ctx.DrawRectangle(Res("Lab.Surface.Panel"), new Pen(Res("Lab.Border.Subtle"), 1), card, radius, radius);
            ctx.FillRectangle(Res("Lab.Text.Primary"), new Rect(card.X + 4, card.Y + 4, 16, 2));
            ctx.FillRectangle(Res("Lab.Text.Secondary"), new Rect(card.X + 4, card.Y + 9, 26, 1.5));
            ctx.DrawRectangle(null, new Pen(Res(pills[i]), 1), new Rect(card.X + 4, card.Y + 13, 12, 4.5), 2, 2);
        }

        // Type in the display face
        var face = new Typeface(Val("Lab.Font.Display", FontFamily.Default));
        var aa = new FormattedText("Aa", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 14, Res("Lab.Text.Primary"));
        ctx.DrawText(aa, new Point(24, bounds.Height - 3 - aa.Height));

        // Four accents
        string[] accents = ["Lab.Accent.Primary", "Lab.Accent.Info", "Lab.Accent.Link", "Lab.Accent.Error"];
        for (var i = 0; i < accents.Length; i++)
        {
            ctx.DrawEllipse(Res(accents[i]), null, new Point(bounds.Width - 25 + i * 6, bounds.Height - 10), 2.4, 2.4);
        }
    }
}
