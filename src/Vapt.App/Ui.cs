using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Vapt.Core;

namespace Vapt;

/// <summary>Fábricas e utilidades de interface repetidas nas páginas.</summary>
internal static class Ui
{
    public static nint WindowHandle => App.MainWindow is { } w ? WinRT.Interop.WindowNative.GetWindowHandle(w) : 0;

    public static SettingsCard Card(string header, string? description, string glyph, FrameworkElement? content) => new()
    {
        Header = header,
        Description = description!,
        HeaderIcon = new FontIcon { Glyph = glyph },
        Content = content!,
    };

    public static TextBlock Text(string text, string style = "BodyTextBlockStyle", bool secondary = false) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources[style],
        Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[secondary ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush"],
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Algarismos de largura fixa: o valor que muda ao vivo não balança.</summary>
    public static TextBlock Tabular(TextBlock text)
    {
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        // O "tnum" desta fonte alarga também a vírgula e o ponto ("1 ,09"): eles ficam em trechos proporcionais.
        var updating = false;
        void Split()
        {
            var value = text.Text;
            if (updating || value.AsSpan().IndexOfAny(',', '.') < 0)
            {
                return;
            }

            updating = true;
            text.Inlines.Clear();
            foreach (var part in NumberText.Split(value))
            {
                var run = new Run { Text = part.Text };
                Typography.SetNumeralAlignment(run, part.Punctuation ? FontNumeralAlignment.Proportional : FontNumeralAlignment.Tabular);
                text.Inlines.Add(run);
            }

            updating = false;
        }

        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Split());
        Split();
        return text;
    }

    /// <summary>
    /// Troca o texto de um bloco tabular. Repetir o mesmo valor não avisa a propriedade, mas desfaria os trechos: por isso compara.
    /// </summary>
    public static void SetText(TextBlock text, string value)
    {
        if (text.Text != value)
        {
            text.Text = value;
        }
    }

    public static void Tabular(params TextBlock[] texts)
    {
        foreach (var text in texts)
        {
            Tabular(text);
        }
    }

    /// <summary>Abas que rolam de lado quando não cabem: roda do mouse e aba escolhida sempre à vista.</summary>
    public static void ScrollTabs(ScrollViewer scroll, SelectorBar bar)
    {
        scroll.PointerWheelChanged += (_, e) =>
        {
            if (scroll.ScrollableWidth <= 0)
            {
                return;
            }

            var delta = e.GetCurrentPoint(scroll).Properties.MouseWheelDelta;
            scroll.ChangeView(scroll.HorizontalOffset - delta, null, null, disableAnimation: false);
            e.Handled = true;
        };
        scroll.SizeChanged += (_, _) => bar.SelectedItem?.StartBringIntoView();
        bar.SelectionChanged += (_, _) => bar.SelectedItem?.StartBringIntoView();
    }

    /// <summary>Descrição com o selo de risco embaixo, dizendo o motivo.</summary>
    public static FrameworkElement WithWarning(string description, string warning)
    {
        var line = new Grid { ColumnSpacing = 6 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var brush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
        line.Children.Add(new FontIcon { Glyph = "\uE7BA", FontSize = 12, Foreground = brush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
        var text = new TextBlock { Text = warning, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = brush, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(text, 1);
        line.Children.Add(text);
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = description,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(line);
        return panel;
    }

    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string primary, bool destructive = false)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new ScrollViewer { Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, MaxHeight = 420 },
            PrimaryButtonText = primary,
            CloseButtonText = "Cancelar",
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
            RequestedTheme = App.MainWindow?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task InfoAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
            RequestedTheme = App.MainWindow?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default,
        };
        await dialog.ShowAsync();
    }

    /// <summary>Aviso "precisa de administrador" com botão que reabre o Vapt elevado.</summary>
    public static InfoBar AdminBar(string pageTag, string message)
    {
        var bar = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Precisa de administrador",
            Message = message,
            IsClosable = false,
            IsOpen = !Core.Elevation.IsAdministrator,
            Margin = new Thickness(0, 0, 0, 8),
        };
        var button = new Button { Content = "Reiniciar como administrador" };
        button.Click += (_, _) => App.RestartAsAdmin(pageTag);
        bar.ActionButton = button;
        return bar;
    }

    public static void ShowStatus(InfoBar bar, InfoBarSeverity severity, string message, Microsoft.UI.Xaml.Controls.Primitives.ButtonBase? action = null)
    {
        bar.Severity = severity;
        bar.Message = message;
        bar.ActionButton = action;
        bar.IsOpen = true;
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Core.Log.Warn($"Explorer: {ex.Message}");
        }
    }

    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Core.Log.Warn($"Abrir {target}: {ex.Message}");
        }
    }
}
