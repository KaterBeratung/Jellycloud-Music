using JellycloudMusic.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace JellycloudMusic;

// Die Versionshinweise eines Updates, gesetzt statt mit ihren Markdown-Zeichen.
public sealed partial class MainWindow
{
    private static StackPanel NotesView(string markdown)
    {
        var panel = new StackPanel { Spacing = 10 };
        StackPanel? list = null;
        foreach (var block in ReleaseNotes.Parse(markdown))
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
            foreach (var span in block.Spans) line.Inlines.Add(Piece(span));
            if (block.Kind == ReleaseNotes.Kind.Item)
            {
                if (list == null) panel.Children.Add(list = new StackPanel { Spacing = 4 });
                // Der Punkt steht in eigener Spalte, damit umbrochene Zeilen bündig unter dem Text bleiben.
                var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(block.Level * 16, 0, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new TextBlock { Text = block.Mark });
                Grid.SetColumn(line, 1);
                row.Children.Add(line);
                list.Children.Add(row);
                continue;
            }
            list = null;
            if (block.Kind == ReleaseNotes.Kind.Heading)
            {
                line.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                line.FontSize = block.Level == 1 ? 18 : block.Level == 2 ? 16 : 14;
                AutomationProperties.SetHeadingLevel(line, block.Level == 1 ? AutomationHeadingLevel.Level1 : AutomationHeadingLevel.Level2);
            }
            panel.Children.Add(line);
        }
        return panel;
    }

    private static Inline Piece(ReleaseNotes.Span span)
    {
        var run = new Run { Text = span.Text };
        if (span.Bold) run.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        if (span.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        if (span.Code) run.FontFamily = new FontFamily("Consolas");
        if (span.Link is not { } address) return run;
        var link = new Hyperlink { NavigateUri = address, Foreground = (Brush)Application.Current.Resources["Accent"] };
        link.Inlines.Add(run);
        return link;
    }
}
