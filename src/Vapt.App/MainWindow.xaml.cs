using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Vapt.Core;
using Vapt.Core.Navigation;
using Vapt.Core.Perf;
using Vapt.Pages;

namespace Vapt;

public sealed partial class MainWindow : Window
{
    /// <summary>Seção das Configurações (item próprio no rodapé do menu).</summary>
    private const string SettingsSection = "configuracoes";

    private readonly Stack<NavTarget> _back = new();
    private NavTarget? _current;
    private readonly PanePolicy _pane = new();
    private bool _syncingSelection;
    private bool _openingPane;
    private bool _paneOpenedBySearch;
    private bool _pointerDown;
    private bool _closeAfterPointer;
    private long _paneClosedBySearchAt = -1000;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Vapt.ico"));
        AdminBadge.Visibility = Elevation.IsAdministrator ? Visibility.Visible : Visibility.Collapsed;
        ConfigureSize();
        BuildNavigation();
        // O Vapt 2 é só escuro: botões de legenda da barra de título claros sobre o fundo escuro.
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.Dark;

        AppWindow.Closing += async (_, e) =>
        {
            if (App.Busy && Content.XamlRoot is { } root)
            {
                e.Cancel = true;
                try
                {
                    await Ui.InfoAsync(root, "Só um instante", "O Vapt está terminando um conserto. Feche quando ele acabar.");
                }
                catch (Exception)
                {
                    // já havia um diálogo aberto
                }
            }
        };

        // Atualização automática: alguns segundos depois de abrir e a cada 6 horas.
        Closed += (_, _) =>
        {
            GameOverlay.Stop(); // fecha também a sessão de medição de FPS do Windows
            Updater.ApplyOnExitIfReady();
        };
        if (Environment.GetCommandLineArgs().Contains("--smoke"))
        {
            return; // a verificação só monta páginas: nada de overlay nem de atualização
        }

        GameOverlay.Options = App.Settings.Overlay;
        if (App.Settings.OverlayAtStart || Environment.GetCommandLineArgs().Contains("--overlay"))
        {
            GameOverlay.Start();
        }
        if (App.Settings.AutoUpdate)
        {
            _ = CheckUpdatesSoonAsync();
            _updateTimer = DispatcherQueue.CreateTimer();
            _updateTimer.Interval = TimeSpan.FromHours(6);
            _updateTimer.Tick += async (_, _) => await CheckUpdatesAsync();
            _updateTimer.Start();
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _updateTimer;

    private async Task CheckUpdatesSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        await CheckUpdatesAsync();
    }

    /// <summary>Procura, baixa e avisa. Também usado pelo botão das Configurações.</summary>
    public async Task<UpdateState> CheckUpdatesAsync()
    {
        var state = await Updater.CheckAndDownloadAsync();
        if (state == UpdateState.Ready)
        {
            ShowUpdateReady();
        }

        return state;
    }

    public void ShowUpdateReady()
    {
        var restart = new Button { Content = "Reiniciar e atualizar", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        restart.Click += (_, _) => Updater.ApplyAndRestart();
        UpdateBar.Message = $"A versão {Updater.ReadyVersion} já foi baixada. Reinicie agora ou ela entra sozinha quando você fechar o Vapt.";
        UpdateBar.ActionButton = restart;
        UpdateBar.IsOpen = true;
    }

    /// <summary>Quantos problemas o check-up achou, no item Início (e no nome que o leitor de tela diz).</summary>
    public void SetHomeBadge(int problems)
    {
        if (NavView.MenuItems.FirstOrDefault() is not NavigationViewItem home)
        {
            return;
        }

        home.InfoBadge = problems == 0 ? null : new InfoBadge
        {
            Value = problems,
            Background = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"],
            Foreground = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"],
        };
        AutomationProperties.SetName(home, problems switch { 0 => "Início", 1 => "Início, 1 problema", _ => $"Início, {problems} problemas" });
    }

    private void BuildNavigation()
    {
        foreach (var section in NavigationModel.Sections.Where(s => s.Tag != SettingsSection))
        {
            var item = new NavigationViewItem
            {
                Content = section.Label,
                Tag = section.Tag,
                Icon = NavIcons.For(section.Tag) is { } path
                    ? new PathIcon { Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), path) }
                    : new FontIcon { Glyph = section.Glyph },
            };
            // Recolhido, o item é só o ícone: o leitor de tela precisa do nome (a dica o NavigationView já mostra).
            AutomationProperties.SetName(item, section.Label);
            NavView.MenuItems.Add(item);
        }

        // Recolher o menu esconde a caixa de busca: a lista dela fecha junto.
        NavView.PaneClosing += (_, _) =>
        {
            SearchBox.IsSuggestionListOpen = false;
            _paneOpenedBySearch = false;
        };
        // O botão de menu e o tamanho da janela usam SetPane; qualquer outra abertura (Ctrl+K, lupa) é só para buscar.
        NavView.PaneOpening += (_, _) => _paneOpenedBySearch = NavView.IsLoaded && !_openingPane;
        SearchBox.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(CloseSearchPane);
        // Com o botão do mouse ainda apertado, o foco já saiu mas o clique não terminou: recolher agora o menu
        // moveria o alvo debaixo do cursor. Espera soltar (ou cancelar), e só então recolhe.
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _pointerDown = true), true);
        PointerEventHandler pointerUp = (_, _) =>
        {
            _pointerDown = false;
            if (_closeAfterPointer)
            {
                _closeAfterPointer = false;
                DispatcherQueue.TryEnqueue(CloseSearchPane);
            }
        };
        RootGrid.AddHandler(UIElement.PointerReleasedEvent, pointerUp, true);
        RootGrid.AddHandler(UIElement.PointerCanceledEvent, pointerUp, true);
        RootGrid.AddHandler(UIElement.PointerCaptureLostEvent, pointerUp, true);
        RootGrid.SizeChanged += (_, e) => FitPane(e.NewSize.Width);
        // O item de Configurações só existe depois que o menu carrega.
        NavView.Loaded += (_, _) =>
        {
            if (NavView.SettingsItem is NavigationViewItem settings)
            {
                settings.Content = NavigationModel.Sections.First(s => s.Tag == SettingsSection).Label;
                AutomationProperties.SetName(settings, (string)settings.Content);
            }

            // Ao carregar, o menu se abre por conta própria: vale o que a largura pede, e isso não é busca.
            if (_pane.Wanted is { } open)
            {
                SetPane(open);
            }

            _paneOpenedBySearch = false;
        };

        Go(NavigationModel.Resolve("inicio"));
    }

    private string? _pendingTag;

    /// <summary>Abre uma seção ou aba pela tag (inclusive as antigas, de uma página por item).</summary>
    public void NavigateTo(string tag)
    {
        if (!NavView.IsLoaded)
        {
            if (_pendingTag is null)
            {
                NavView.Loaded += (_, _) =>
                {
                    if (_pendingTag is { } pending)
                    {
                        _pendingTag = null;
                        NavigateTo(pending);
                    }
                };
            }

            _pendingTag = tag;
            return;
        }

        // Go ignora o destino idêntico ao aberto; um resultado da busca em outra aba da mesma seção leva até ele.
        Go(NavigationModel.Resolve(tag));
    }

    /// <summary>Único ponto que troca de página: menu, abas, busca, botões das páginas e voltar passam por aqui.</summary>
    private void Go(NavTarget target, bool remember = true)
    {
        if (target == _current)
        {
            return;
        }

        try
        {
            if (target.Section == _current?.Section && ContentFrame.Content is SectionPage open)
            {
                open.ShowTab(target);
            }
            else
            {
                if (!ContentFrame.Navigate(typeof(SectionPage), target, new EntranceNavigationTransitionInfo()))
                {
                    throw new InvalidOperationException($"A seção {target.Section} não abriu.");
                }

                if (ContentFrame.Content is SectionPage page)
                {
                    page.TabPicked += picked => Go(picked);
                }
            }
        }
        catch
        {
            // A página não montou (o App.UnhandledException trata o erro): o que está na tela é desconhecido.
            // Sem destino atual, qualquer item do menu, aba ou busca navega de novo, inclusive o mesmo.
            _current = null;
            AppTitleBar.IsBackButtonVisible = _back.Count > 0;
            SyncSelection();
            throw;
        }

        if (remember && _current is { } previous)
        {
            _back.Push(previous);
        }

        _current = target;
        AppTitleBar.IsBackButtonVisible = _back.Count > 0;
        SyncSelection();
    }

    /// <summary>Marca no menu a seção aberta, sem navegar de novo.</summary>
    private void SyncSelection()
    {
        _syncingSelection = true;
        try
        {
            NavView.SelectedItem = _current?.Section == SettingsSection
                ? NavView.SettingsItem
                : NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == _current?.Section);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingSelection)
        {
            return;
        }

        var tag = args.IsSettingsSelected ? SettingsSection : args.SelectedItemContainer?.Tag as string;
        if (tag is not null && tag != _current?.Section)
        {
            Go(NavigationModel.Resolve(tag));
        }
    }

    /// <summary>Tag antiga da aba visível (a da seção quando ela não tem abas).</summary>
    public string CurrentTag => NavigationModel.TagOf(_current ?? NavigationModel.Resolve(null));

    // ── Busca ────────────────────────────────────────────────────────────

    public static Visibility VisibleIfText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnSearchShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot).Any(p => p.Child is ContentDialog))
        {
            return; // com um diálogo aberto a busca fica atrás dele
        }

        // Recolhido, o menu troca a caixa por um botão: abre antes de focar.
        NavView.IsPaneOpen = true;
        NavView.UpdateLayout();
        FocusSearch(retry: true);
    }

    private void FocusSearch(bool retry)
    {
        if (SearchBox.Focus(FocusState.Programmatic))
        {
            ShowHits();
        }
        else if (retry)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusSearch(retry: false));
        }
    }

    private void ShowHits()
    {
        SearchBox.ItemsSource = SearchIndex.Search(SearchBox.Text);
        SearchBox.IsSuggestionListOpen = true;
    }

    private void OnSearchFocus(object sender, RoutedEventArgs e)
    {
        // Só com clique ou Tab: o foco automático ao abrir a janela não mostra a lista.
        if (e.OriginalSource is Control { FocusState: FocusState.Pointer or FocusState.Keyboard })
        {
            ShowHits();
        }
    }

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ShowHits();
        }
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var hit = args.ChosenSuggestion as SearchHit
            ?? (string.IsNullOrWhiteSpace(args.QueryText) ? null : SearchIndex.Search(args.QueryText, 1).FirstOrDefault());
        if (hit is null)
        {
            return;
        }

        sender.Text = "";
        sender.IsSuggestionListOpen = false;
        if (_paneOpenedBySearch)
        {
            NavView.IsPaneOpen = false;
        }

        NavigateTo(hit.Tag);
    }

    /// <summary>Monta cada aba de cada seção (sem mostrar a janela) e devolve quantas falharam.</summary>
    public int SmokeTest()
    {
        var failures = 0;
        foreach (var section in NavigationModel.Sections)
        {
            for (var tab = 0; tab < Math.Max(1, section.Tabs.Count); tab++)
            {
                var target = new NavTarget(section.Tag, tab);
                var name = NavigationModel.TagOf(target);
                try
                {
                    var type = SectionPage.PageFor(target);
                    name = type.Name;
                    Go(target);
                    if ((ContentFrame.Content as SectionPage)?.Current?.GetType() != type || CurrentTag != NavigationModel.TagOf(target))
                    {
                        throw new InvalidOperationException("A página não apareceu na seção.");
                    }

                    Log.Info($"Smoke: {name} ok ({section.Tag}, aba {tab}).");
                }
                catch (Exception ex)
                {
                    failures++;
                    Log.Error($"Smoke: {name} falhou.", ex);
                }
            }
        }

        Log.Info(failures == 0 ? "Smoke: todas as páginas montaram." : $"Smoke: {failures} página(s) falharam.");
        return failures;
    }

    private void OnTitleBarBackRequested(TitleBar sender, object args)
    {
        if (_back.TryPeek(out var previous))
        {
            Go(previous, remember: false); // se a página não abrir, Go lança e a pilha fica como estava
            _back.Pop();
            AppTitleBar.IsBackButtonVisible = _back.Count > 0;
        }
    }

    // ── Menu recolhido ───────────────────────────────────────────────────

    private void SetPane(bool open)
    {
        _paneOpenedBySearch = false;
        _openingPane = true;
        NavView.IsPaneOpen = open;
        _openingPane = false;
    }

    private void FitPane(double width)
    {
        if (_pane.Resize(width) is { } open)
        {
            SetPane(open);
        }
    }

    /// <summary>O menu aberto só para buscar volta a recolher quando o foco sai da caixa.</summary>
    private void CloseSearchPane()
    {
        if (_paneOpenedBySearch && NavView.IsPaneOpen && _pointerDown)
        {
            _closeAfterPointer = true;
            return;
        }

        if (_paneOpenedBySearch && NavView.IsPaneOpen && !FocusInSearch())
        {
            _paneClosedBySearchAt = Environment.TickCount64;
            NavView.IsPaneOpen = false;
        }
    }

    private bool FocusInSearch()
    {
        var node = FocusManager.GetFocusedElement(RootGrid.XamlRoot) as DependencyObject;
        // A lista de sugestões fica num popup, fora da árvore da caixa.
        // O menu de contexto (recortar, colar...) da caixa também é um popup: o foco nele ainda é da busca.
        while (node is not null && node != SearchBox && node is not FrameworkElement { Name: "SuggestionsList" }
            && node is not (MenuFlyoutPresenter or FlyoutPresenter)
            && node.GetType().Name != "CommandBarFlyoutCommandBar")
        {
            node = VisualTreeHelper.GetParent(node);
        }

        return node is not null;
    }

    private void OnTitleBarPaneToggleRequested(TitleBar sender, object args)
    {
        // O clique no botão tirou o foco da busca e já recolheu o menu: não abre de novo.
        if (Environment.TickCount64 - _paneClosedBySearchAt < 400)
        {
            return;
        }

        _pane.UserToggled();
        SetPane(!NavView.IsPaneOpen);
    }

    private void ConfigureSize()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(800 * scale);
            presenter.PreferredMinimumHeight = (int)(500 * scale);
        }

        var width = (int)(1360 * scale);
        var height = (int)(860 * scale);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width,
            height));
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
