using Avalonia.Controls;
using LiveMarkdown.Avalonia;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>
/// Where the reader may load a picture from. A branch's docs can come from anyone, so a doc never makes the app
/// fetch from the web or read a file outside its own folder: web pictures (build badges, say) show as links with
/// their alt text instead, and local ones load only from under the root.
/// </summary>
public static class DocsImages
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico",
    };

    /// <summary>
    /// Turns every picture with a web address (<c>![alt](https://…)</c>, reference-style ones too) into a plain link,
    /// by dropping its <c>!</c>, so its alt text shows and nothing is fetched.
    /// </summary>
    public static string WebPicturesAsLinks(string markdown)
    {
        if (!markdown.Contains("!["))
        {
            return markdown;
        }

        MarkdownDocument doc;
        try
        {
            doc = Markdig.Markdown.Parse(markdown, Pipeline);
        }
        catch (Exception)
        {
            return markdown;
        }

        var bangs = doc.Descendants<LinkInline>()
            .Where(l => l.IsImage && IsWeb(l.Url) && l.Span.Start >= 0 && l.Span.Start < markdown.Length && markdown[l.Span.Start] == '!')
            .Select(l => l.Span.Start)
            .OrderByDescending(i => i)
            .ToList();
        if (bangs.Count == 0)
        {
            return markdown;
        }

        var text = new System.Text.StringBuilder(markdown);
        foreach (var at in bangs)
        {
            text.Remove(at, 1);
        }

        return text.ToString();
    }

    private static bool IsWeb(string? url) =>
        url is not null && (url.StartsWith("//", StringComparison.Ordinal)
            || (Uri.TryCreate(url, UriKind.Absolute, out var u) && !u.IsFile && u.Scheme is not "data"));

    /// <summary>
    /// Gives every picture in <paramref name="renderer"/> the loaders that keep it to <paramref name="root"/>: files
    /// under the root and inline <c>data:</c> pictures, nothing from the web. The renderer's own default list
    /// includes the web, and it picks a loader the moment a picture's address is set, before any style could change
    /// it, so the list is put on each picture as it is made.
    /// </summary>
    public static IDisposable KeepTo(MarkdownRenderer renderer, Func<string> root)
    {
        IReadOnlyCollection<AsyncImageLoaderHandler> handlers = [new RootedFileHandler(root), DataUrlAsyncImageLoaderHandler.Shared];
        return renderer.NodeHooks.Register<LinkInlineNode>(beforeUpdate: ctx =>
        {
            if (ctx.Element is Link { Image: null } link && ctx.MarkdownObject is LinkInline { IsImage: true })
            {
                var image = new Image();
                image.Classes.Add("Link");
                AsyncImageLoader.SetHandlers(image, handlers);
                link.Image = image;
            }
            else if (ctx.Element is Link { Image: { } existing } && !ReferenceEquals(AsyncImageLoader.GetHandlers(existing), handlers))
            {
                AsyncImageLoader.SetHandlers(existing, handlers);
            }
        });
    }

    /// <summary>Reads <c>file:</c> pictures, and only ones under the root.</summary>
    internal sealed class RootedFileHandler(Func<string> root) : AsyncImageLoaderHandler
    {
        public const long MaxBytes = 20 * 1024 * 1024;

        public override IEnumerable<string> SupportedSchemes => ["file"];

        public override Task<Stream> LoadAsync(Uri uri, CancellationToken cancellationToken)
        {
            if (!uri.IsFile)
            {
                throw new NotSupportedException("Only files are read.");
            }

            var path = Path.GetFullPath(uri.LocalPath);
            if (!DocLibrary.Inside(root(), path) || !PictureTypes.Contains(Path.GetExtension(path)))
            {
                throw new UnauthorizedAccessException("Pictures load only from the docs' own folder.");
            }

            // No link anywhere on the way down from the root, folder or file: one could lead anywhere.
            var top = Path.GetFullPath(root());
            var step = top;
            foreach (var part in Path.GetRelativePath(top, path).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                step = Path.Combine(step, part);
                FileSystemInfo here = Directory.Exists(step) ? new DirectoryInfo(step) : new FileInfo(step);
                if (here.LinkTarget is not null)
                {
                    throw new UnauthorizedAccessException("Pictures load only from the docs' own folder, never through a link.");
                }
            }

            var info = new FileInfo(path);

            if (info.Length > MaxBytes)
            {
                throw new IOException("The picture is too big to show.");
            }

            return Task.FromResult<Stream>(File.OpenRead(path));
        }
    }
}
