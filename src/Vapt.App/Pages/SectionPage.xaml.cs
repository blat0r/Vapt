using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Vapt.Core.Navigation;

namespace Vapt.Pages;

/// <summary>Cabeçalho da seção (título, descrição e abas) com a página da aba num quadro interno.</summary>
public sealed partial class SectionPage : Page
{
    /// <summary>Tag antiga → página. A altura mínima vale para as que têm topo fixo e não rolam inteiras.</summary>
    private static readonly (string Tag, Type Page, double MinHeight)[] Map =
    [
        ("inicio", typeof(HomePage), 0),
        ("cleanup", typeof(CleanupPage), 280),
        ("disk", typeof(DiskPage), 420),
        ("duplicates", typeof(DuplicatesPage), 360),
        ("tweaks", typeof(TweaksPage), 0),
        ("startup", typeof(StartupPage), 0),
        ("turbo", typeof(TurboPage), 0),
        ("memory", typeof(MemoryPage), 0),
        ("debloat", typeof(DebloatPage), 420),
        ("apps", typeof(AppsPage), 400),
        ("system", typeof(SystemPage), 320),
        ("sensors", typeof(SensorsPage), 590),
        ("bench", typeof(BenchPage), 0),
        ("stress", typeof(StressPage), 0),
        ("oc", typeof(OverclockPage), 0),
        ("overlay", typeof(OverlayPage), 0),
        ("network", typeof(NetworkPage), 0),
        ("usb", typeof(UsbPage), 400),
        ("repair", typeof(RepairPage), 0),
        ("settings", typeof(SettingsPage), 0),
    ];

    private static readonly Dictionary<NavTarget, (Type Page, double MinHeight)> Pages =
        Map.ToDictionary(m => NavigationModel.Resolve(m.Tag), m => (m.Page, m.MinHeight));

    private NavTarget? _target;
    private double _minHeight;

    public SectionPage()
    {
        InitializeComponent();
        Ui.ScrollTabs(TabScroll, TabBar);
        // Fora da tela a seção solta a página da aba (que já recebeu o próprio Unloaded).
        Unloaded += (_, _) => Body.Content = null;
    }

    /// <summary>O usuário escolheu outra aba.</summary>
    public event Action<NavTarget>? TabPicked;

    /// <summary>Página da aba visível.</summary>
    public object? Current => Body.Content;

    public static Type PageFor(NavTarget target) => Pages[target].Page;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var target = (NavTarget)e.Parameter;
        var section = NavigationModel.Sections.First(s => s.Tag == target.Section);
        // O Início tem o próprio topo.
        Header.Visibility = section.Tag == "inicio" ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Text = section.Label;
        DescriptionText.Text = section.Description;
        TabScroll.Visibility = section.Tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tab in section.Tabs)
        {
            TabBar.Items.Add(new SelectorBarItem { Text = tab.Label });
        }

        TabBar.Loaded += (_, _) =>
        {
            // A aba escolhida pode estar fora da área visível (janela estreita).
            TabBar.SelectedItem?.StartBringIntoView();
            // O leitor de tela vê a lista interna, não o SelectorBar: é ela que leva o nome.
            if (FindChild<ItemsView>(TabBar) is { } list)
            {
                AutomationProperties.SetName(list, "Abas de " + section.Label);
            }
        };
        ShowTab(target);
    }

    /// <summary>Mostra a aba sem refazer a seção.</summary>
    public void ShowTab(NavTarget target)
    {
        if (_target == target)
        {
            return;
        }

        var (page, minHeight) = Pages[target];
        // Só vira o destino atual depois que a página montou; se falhar, a próxima tentativa refaz tudo.
        var previous = _target;
        _target = null;
        try
        {
            _minHeight = minHeight;
            // O mapa do disco usa a janela toda; o cabeçalho acompanha a borda dele.
            HeaderPanel.MaxWidth = page == typeof(DiskPage) ? double.PositiveInfinity : (double)Application.Current.Resources["PageMaxWidth"];
            Root.ChangeView(null, 0, null, disableAnimation: true);
            if (!Body.Navigate(page, null, new SuppressNavigationTransitionInfo()))
            {
                throw new InvalidOperationException($"{page.Name} não abriu.");
            }

            if (Body.Content is FrameworkElement shown)
            {
                shown.Loaded += (_, _) => AccessibleNames.Apply(shown);
            }

            _target = target;
            if (TabBar.Items.Count > 0)
            {
                TabBar.SelectedItem = TabBar.Items[target.Tab];
                TabBar.SelectedItem.StartBringIntoView();
            }

            UpdateHeight();
        }
        catch
        {
            // A aba marcada volta para a que continua na tela (a escolha do usuário não vale se a página falhou).
            if (previous is { } old && TabBar.Items.Count > 0)
            {
                _target = old;
                TabBar.SelectedItem = TabBar.Items[old.Tab];
            }

            throw;
        }
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        // Seleção feita por ShowTab já está em _target; só a escolha do usuário segue adiante.
        var index = sender.Items.IndexOf(sender.SelectedItem);
        if (index >= 0 && _target is { } current && index != current.Tab)
        {
            TabPicked?.Invoke(current with { Tab = index });
        }
    }

    private static T? FindChild<T>(DependencyObject parent)
        where T : class
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? FindChild<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateHeight();

    /// <summary>A página ocupa o resto da janela; se ficar menor que o mínimo dela, a seção inteira rola.</summary>
    private void UpdateHeight()
    {
        if (Root.ActualHeight > 0)
        {
            var header = Header.Visibility == Visibility.Visible ? Header.ActualHeight : 0;
            Layout.Height = Math.Max(Root.ActualHeight, _minHeight > 0 ? header + _minHeight : 0);
        }
    }
}
