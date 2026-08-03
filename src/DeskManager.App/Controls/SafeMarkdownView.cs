using Markdig;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace DeskManager.App.Controls;

public sealed class SafeMarkdownView : ContentControl
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().UseTaskLists().Build();
    private readonly RichTextBlock _document = new() { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };

    public SafeMarkdownView() => Content = _document;

    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(SafeMarkdownView), new PropertyMetadata(string.Empty, OnMarkdownChanged));

    public string Markdown { get => (string)GetValue(MarkdownProperty); set => SetValue(MarkdownProperty, value); }
    public event EventHandler<MarkdownLinkRequestedEventArgs>? LinkRequested;

    private static void OnMarkdownChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SafeMarkdownView)sender).Render(args.NewValue as string ?? string.Empty);

    private void Render(string markdown)
    {
        _document.Blocks.Clear();
        foreach (var block in Markdig.Markdown.Parse(markdown, Pipeline)) RenderBlock(block, 0);
    }

    private void RenderBlock(Markdig.Syntax.Block block, int listDepth)
    {
        switch (block)
        {
            case HeadingBlock heading:
                AddParagraph(heading.Inline, null, heading.Level switch { 1 => 28, 2 => 24, 3 => 20, _ => 18 }, FontWeights.SemiBold);
                break;
            case ParagraphBlock paragraph:
                AddParagraph(paragraph.Inline, listDepth > 0 ? "• " : null, null, null);
                break;
            case ListBlock list:
                foreach (var item in list.OfType<ListItemBlock>())
                    foreach (var child in item) RenderBlock(child, listDepth + 1);
                break;
            case QuoteBlock quote:
                foreach (var child in quote) RenderBlock(child, listDepth);
                break;
            case CodeBlock code:
                _document.Blocks.Add(new Paragraph
                {
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono"),
                    Inlines = { new Run { Text = code.Lines.ToString() } },
                });
                break;
            case ContainerBlock container:
                foreach (var child in container) RenderBlock(child, listDepth);
                break;
        }
    }

    private void AddParagraph(
        ContainerInline? inline,
        string? prefix,
        double? fontSize,
        global::Windows.UI.Text.FontWeight? weight)
    {
        var paragraph = new Paragraph();
        if (fontSize is not null) paragraph.FontSize = fontSize.Value;
        if (weight is not null) paragraph.FontWeight = weight.Value;
        if (prefix is not null) paragraph.Inlines.Add(new Run { Text = prefix });
        if (inline is not null) RenderInlines(inline, paragraph.Inlines);
        _document.Blocks.Add(paragraph);
    }

    private void RenderInlines(ContainerInline container, InlineCollection target)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run { Text = literal.Content.ToString() });
                    break;
                case CodeInline code:
                    target.Add(new Run
                    {
                        Text = code.Content,
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono"),
                    });
                    break;
                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;
                case TaskList:
                    target.Add(new Run { Text = ((TaskList)inline).Checked ? "☑ " : "☐ " });
                    break;
                case EmphasisInline emphasis:
                    var span = new Span();
                    if (emphasis.DelimiterCount >= 2) span.FontWeight = FontWeights.SemiBold;
                    else span.FontStyle = global::Windows.UI.Text.FontStyle.Italic;
                    RenderInlines(emphasis, span.Inlines);
                    target.Add(span);
                    break;
                case LinkInline link when !link.IsImage && IsAllowedLink(link.Url, out var uri):
                    var hyperlink = new Hyperlink();
                    RenderInlines(link, hyperlink.Inlines);
                    hyperlink.Click += (_, _) => LinkRequested?.Invoke(this, new MarkdownLinkRequestedEventArgs(uri));
                    target.Add(hyperlink);
                    break;
                case ContainerInline nested:
                    RenderInlines(nested, target);
                    break;
            }
        }
    }

    public static bool IsAllowedLink(string? value, out Uri target)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            target = parsed;
            return true;
        }

        target = null!;
        return false;
    }
}

public sealed class MarkdownLinkRequestedEventArgs(Uri target) : EventArgs
{
    public Uri Target { get; } = target;
}
