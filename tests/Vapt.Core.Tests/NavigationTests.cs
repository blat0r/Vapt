using Vapt.Core.Navigation;

namespace Vapt.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void Menu_has_the_seven_sections_in_order()
    {
        Assert.Equal(
            ["Início", "Liberar espaço", "Acelerar", "Limpar o Windows", "Programas", "Hardware", "Ferramentas", "Configurações"],
            NavigationModel.Sections.Select(s => s.Label));
        Assert.Equal(
            ["inicio", "espaco", "acelerar", "windows", "programas", "hardware", "ferramentas", "configuracoes"],
            NavigationModel.Sections.Select(s => s.Tag));
        Assert.Equal(
            ["", "", "", "", "", "", "", ""],
            NavigationModel.Sections.Select(s => s.Glyph));
    }

    [Fact]
    public void Descriptions_match_the_spec()
    {
        var d = NavigationModel.Sections.ToDictionary(s => s.Tag, s => s.Description);
        Assert.Equal("", d["inicio"]);
        Assert.Equal("O que dá para apagar sem perder nada seu, e o que está ocupando cada disco.", d["espaco"]);
        Assert.Equal("Ajustes que fazem diferença de verdade. Cada um guarda o valor original e dá para desfazer.", d["acelerar"]);
        Assert.Equal("Tira o que veio com o Windows e você não usa: apps, anúncios, IA e coleta de dados. Dá para desfazer.", d["windows"]);
        Assert.Equal("Desinstala sem deixar rastro, atualiza tudo de uma vez e instala o básico depois de formatar.", d["programas"]);
        Assert.Equal("As peças do seu PC ao vivo: temperatura, saúde e testes.", d["hardware"]);
        Assert.Equal("Internet, pendrive e reparo do Windows.", d["ferramentas"]);
        Assert.Equal("Como o Vapt funciona no seu PC.", d["configuracoes"]);
    }

    [Fact]
    public void Tabs_are_in_menu_order()
    {
        var tabs = NavigationModel.Sections.ToDictionary(s => s.Tag, s => s.Tabs.Select(t => (t.Tag, t.Label)).ToArray());
        Assert.Equal([("cleanup", "Limpeza"), ("disk", "Mapa do disco"), ("duplicates", "Duplicados")], tabs["espaco"]);
        Assert.Equal([("tweaks", "Ajustes do Windows"), ("startup", "Inicialização"), ("turbo", "Turbo para jogar"), ("memory", "Memória")], tabs["acelerar"]);
        Assert.Equal(
            [("system", "Peças"), ("sensors", "Sensores"), ("bench", "Benchmark"), ("stress", "Stress"), ("oc", "Overclock"), ("overlay", "Overlay de FPS")],
            tabs["hardware"]);
        Assert.Equal([("network", "Rede"), ("usb", "Pendrive"), ("repair", "Reparar o Windows")], tabs["ferramentas"]);
        foreach (var single in new[] { "inicio", "windows", "programas", "configuracoes" })
            Assert.Empty(tabs[single]);
    }

    [Theory]
    [InlineData("cleanup", "espaco", 0)] [InlineData("disk", "espaco", 1)] [InlineData("duplicates", "espaco", 2)]
    [InlineData("tweaks", "acelerar", 0)] [InlineData("startup", "acelerar", 1)] [InlineData("debloat", "windows", 0)]
    [InlineData("apps", "programas", 0)] [InlineData("system", "hardware", 0)] [InlineData("sensors", "hardware", 1)]
    [InlineData("bench", "hardware", 2)] [InlineData("stress", "hardware", 3)] [InlineData("oc", "hardware", 4)]
    [InlineData("overlay", "hardware", 5)] [InlineData("network", "ferramentas", 0)] [InlineData("usb", "ferramentas", 1)]
    [InlineData("repair", "ferramentas", 2)] [InlineData("home", "inicio", 0)] [InlineData("settings", "configuracoes", 0)]
    [InlineData("espaco", "espaco", 0)] [InlineData(null, "inicio", 0)] [InlineData("xyz", "inicio", 0)]
    [InlineData("", "inicio", 0)] [InlineData("CLEANUP", "espaco", 0)] [InlineData(" disk ", "espaco", 1)]
    [InlineData("hardware", "hardware", 0)] [InlineData("windows", "windows", 0)]
    public void Legacy_tags_resolve(string? tag, string section, int tab) =>
        Assert.Equal(new NavTarget(section, tab), NavigationModel.Resolve(tag));

    [Fact]
    public void TagOf_round_trips_every_tab()
    {
        foreach (var s in NavigationModel.Sections)
        {
            var count = Math.Max(1, s.Tabs.Count);
            for (var i = 0; i < count; i++)
            {
                var t = new NavTarget(s.Tag, i);
                Assert.Equal(t, NavigationModel.Resolve(NavigationModel.TagOf(t)));
            }
        }
    }

    [Fact]
    public void TagOf_gives_legacy_tag_for_tabs_and_section_tag_otherwise()
    {
        Assert.Equal("bench", NavigationModel.TagOf(new NavTarget("hardware", 2)));
        Assert.Equal("windows", NavigationModel.TagOf(new NavTarget("windows", 0)));
        Assert.Equal("inicio", NavigationModel.TagOf(new NavTarget("inicio", 0)));
    }

    [Theory]
    [InlineData("memoria", "memory")] [InlineData("memória", "memory")] [InlineData("cache da memória", "memory")] [InlineData("jogar", "turbo")]
    [InlineData("PENDRIVE", "usb")] [InlineData("lag", "network")] [InlineData("internet lenta", "network")]
    [InlineData("fps", "overlay")] [InlineData("formatar", "usb")] [InlineData("debloat", "debloat")]
    [InlineData("anuncios", "debloat")] [InlineData("ANÚNCIOS", "debloat")] [InlineData("esquentando", "sensors")]
    [InlineData("disco cheio", "cleanup")] [InlineData("duplic", "duplicates")] [InlineData("inicializacao", "startup")]
    [InlineData("windows quebrado", "repair")] [InlineData("telemetria", "debloat")] [InlineData("desinstalar", "apps")]
    [InlineData("pendrive de boot", "usb")] [InlineData("temperatura", "sensors")]
    public void Search_finds_by_words_accents_and_case(string q, string expectedTag) =>
        Assert.Equal(expectedTag, SearchIndex.Search(q)[0].Tag);

    // Todo rótulo do menu da 1.2.2 (git show v1.2.2:src/Vapt.App/MainWindow.xaml.cs): quem usava a versão antiga busca por eles.
    [Theory]
    [InlineData("Início", "home")] [InlineData("Meu PC", "system")] [InlineData("Limpeza", "cleanup")]
    [InlineData("Otimizações", "tweaks")] [InlineData("Inicialização", "startup")] [InlineData("Aplicativos", "apps")]
    [InlineData("Debloat", "debloat")] [InlineData("Ferramentas", "ferramentas")] [InlineData("Espaço em disco", "disk")]
    [InlineData("Duplicados", "duplicates")] [InlineData("Rede", "network")] [InlineData("Pendrive", "usb")]
    [InlineData("Reparar", "repair")] [InlineData("Desempenho", "sensors")] [InlineData("Sensores", "sensors")]
    [InlineData("Benchmark", "bench")] [InlineData("Stress test", "stress")] [InlineData("Overclock", "oc")]
    [InlineData("Overlay de FPS", "overlay")] [InlineData("Configurações", "settings")]
    public void Every_menu_label_of_1_2_2_finds_its_page(string label, string tag) =>
        Assert.Equal(NavigationModel.Resolve(tag), NavigationModel.Resolve(SearchIndex.Search(label)[0].Tag));

    [Theory]
    [InlineData("otimizar", "tweaks")] [InlineData("desfazer", "tweaks")] [InlineData("ponto de restauracao", "tweaks")]
    [InlineData("arquivos duplicados", "duplicates")] [InlineData("dns", "network")] [InlineData("backup", "settings")]
    [InlineData("tema", "settings")] [InlineData("atualizar o vapt", "settings")] [InlineData("atualizar programas", "apps")]
    [InlineData("exportar", "system")] [InlineData("tela azul", "repair")]
    public void Words_of_1_2_find_their_page(string q, string tag) =>
        Assert.Equal(NavigationModel.Resolve(tag), NavigationModel.Resolve(SearchIndex.Search(q)[0].Tag));

    [Fact]
    public void Ambiguous_words_list_every_page()
    {
        var update = SearchIndex.Search("atualizar").Select(h => h.Tag).ToList();
        Assert.Contains("settings", update);
        Assert.Contains("apps", update);
        // "Desempenho" era um grupo do menu: aparecem as cinco páginas dele, na ordem.
        Assert.Equal(["sensors", "bench", "stress", "oc", "overlay"], SearchIndex.Search("desempenho").Select(h => h.Tag));
    }

    [Fact]
    public void Multi_word_synonym_typed_partially_still_hits()
    {
        Assert.Equal("network", SearchIndex.Search("internet le")[0].Tag);
        Assert.Equal("network", SearchIndex.Search("lenta")[0].Tag);
        Assert.Equal("usb", SearchIndex.Search("pendrive de b")[0].Tag);
        Assert.Equal("cleanup", SearchIndex.Search("disco ch")[0].Tag);
    }

    [Fact]
    public void Prefix_ranks_above_substring()
    {
        // "re": Rede e Reparar são prefixo; Hardware só contém "re" no fim
        var tags = SearchIndex.Search("re", 50).Select(h => h.Tag).ToList();
        Assert.Equal("network", tags[0]);
        Assert.Contains("hardware", tags);
        Assert.True(tags.IndexOf("network") < tags.IndexOf("hardware"));
        Assert.True(tags.IndexOf("repair") < tags.IndexOf("hardware"));
    }

    [Fact]
    public void Ties_keep_menu_order()
    {
        // Rede e Reparar empatam (prefixo de "re"); vale a ordem do menu
        var tags = SearchIndex.Search("re", 50).Select(h => h.Tag).ToList();
        Assert.True(tags.IndexOf("network") < tags.IndexOf("repair"));
    }

    [Fact]
    public void Section_and_tab_hits_carry_their_own_tags()
    {
        var sec = SearchIndex.Search("liberar")[0];
        Assert.Equal("espaco", sec.Tag);
        Assert.Equal("Liberar espaço", sec.Title);
        var tab = SearchIndex.Search("mapa")[0];
        Assert.Equal("disk", tab.Tag);
        Assert.Equal("Mapa do disco", tab.Title);
    }

    [Fact]
    public void Never_two_hits_for_the_same_target()
    {
        foreach (var q in new[] { "windows", "debloat", "disco", "a", "e", "inicializacao", "fps", "o" })
        {
            var targets = SearchIndex.Search(q, 50).Select(h => NavigationModel.Resolve(h.Tag)).ToList();
            Assert.Equal(targets.Count, targets.Distinct().Count());
        }
    }

    [Fact]
    public void Max_limits_results()
    {
        Assert.True(SearchIndex.Search("a", 50).Count > 3);
        Assert.Equal(3, SearchIndex.Search("a", 3).Count);
        Assert.True(SearchIndex.Search("a").Count <= 8);
        Assert.Equal(2, SearchIndex.Search("", 2).Count);
        Assert.Empty(SearchIndex.Search("a", 0));
    }

    [Fact]
    public void Empty_or_nonsense_search_is_safe()
    {
        Assert.Equal(7, SearchIndex.Search("").Count);
        Assert.Equal(7, SearchIndex.Search("   ").Count);
        Assert.Equal(7, SearchIndex.Search(null).Count);
        Assert.Empty(SearchIndex.Search("zzzqqq"));
        Assert.DoesNotContain(SearchIndex.Search(""), h => h.Tag == "configuracoes");
        Assert.Equal("inicio", SearchIndex.Search("")[0].Tag);
    }

    [Fact]
    public void Word_start_counts_even_when_the_text_also_has_it_mid_word()
    {
        // "e" aparece no meio de "liberar" antes de começar "espaço"
        Assert.Equal("espaco", SearchIndex.Search("e")[0].Tag);
        // "c" aparece no meio de "disco" antes de começar "cheio": o sinônimo (2) vence a seção (1) no mesmo destino
        var tags = SearchIndex.Search("c", 50).Select(h => h.Tag).ToList();
        Assert.Contains("cleanup", tags);
        Assert.DoesNotContain("espaco", tags);
    }

    [Fact]
    public void Lone_surrogate_in_the_query_does_not_throw()
    {
        Assert.Empty(SearchIndex.Search("zzzqqq\uD83D"));
        Assert.Equal("network", SearchIndex.Search("rede\uD83D")[0].Tag);
        Assert.Equal(7, SearchIndex.Search("\uD83D").Count);
        Assert.Empty(SearchIndex.Search("zzzqqq\uDE00"));
    }

    [Fact]
    public void Repeated_inner_whitespace_matches()
    {
        Assert.Equal("network", SearchIndex.Search("internet  lenta")[0].Tag);
        Assert.Equal("cleanup", SearchIndex.Search(" disco \t  cheio ")[0].Tag);
    }

    [Fact]
    public void Search_can_find_settings()
    {
        Assert.Equal("configuracoes", SearchIndex.Search("configuracoes")[0].Tag);
        Assert.Equal("configuracoes", SearchIndex.Search("CONFIGURAÇÕES")[0].Tag);
    }
}
