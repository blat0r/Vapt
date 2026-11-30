using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Vapt;

/// <summary>
/// Dá nome, para o leitor de tela, aos controles que o XAML deixou sem: pelo texto dentro do botão
/// (que pode mudar), pela dica ou pelo título do cartão em volta.
/// </summary>
internal static class AccessibleNames
{
    public static void Apply(DependencyObject root, string? card = null)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var title = child switch
            {
                SettingsCard c => c.Header as string ?? card,
                SettingsExpander e => e.Header as string ?? card,
                _ => card,
            };
            if (child is Control control and (ButtonBase or ComboBox or ToggleSwitch or Slider or TextBox)
                && AutomationProperties.GetName(control).Length == 0 && AutomationProperties.GetLabeledBy(control) is null)
            {
                Name(control, title);
            }

            Apply(child, title);
        }
    }

    private static void Name(Control control, string? card)
    {
        // "Texto simples" já vira nome sozinho.
        if (control is ContentControl { Content: string text } && text.Length > 0)
        {
            return;
        }

        if (control is ButtonBase and not SettingsCard and ContentControl { Content: DependencyObject content } && FindText(content) is { } label)
        {
            AutomationProperties.SetLabeledBy(control, label);
        }
        else if (ToolTipService.GetToolTip(control) is string tip)
        {
            AutomationProperties.SetName(control, tip);
        }
        else if (card is not null && control is not SettingsCard)
        {
            AutomationProperties.SetName(control, card);
        }
    }

    private static TextBlock? FindText(DependencyObject root)
    {
        if (root is TextBlock text)
        {
            return text;
        }

        if (root is Panel panel)
        {
            return panel.Children.Select(FindText).FirstOrDefault(t => t is not null);
        }

        return null;
    }
}
