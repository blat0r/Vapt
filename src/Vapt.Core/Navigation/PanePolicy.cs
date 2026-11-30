namespace Vapt.Core.Navigation;

/// <summary>Quando o menu lateral recolhe sozinho: janela estreita recolhe, larga abre, até o usuário escolher.</summary>
public sealed class PanePolicy
{
    /// <summary>Abaixo desta largura (DIPs) o menu aberto deixa pouco espaço para a página.</summary>
    public const double NarrowBelow = 1100;

    private bool? _wide;
    private bool _manual;

    /// <summary>Estado que o menu deve assumir nesta largura, ou nulo para não mexer.</summary>
    public bool? Resize(double width)
    {
        if (width <= 0) return null;
        var wide = width >= NarrowBelow;
        if (wide == _wide) return null;
        _wide = wide;
        return _manual ? null : wide;
    }

    /// <summary>Estado que a largura atual pede, ou nulo se ela ainda não é conhecida ou o usuário já escolheu.</summary>
    public bool? Wanted => _manual ? null : _wide;

    /// <summary>O usuário abriu ou recolheu o menu: a escolha dele vale até fechar o app.</summary>
    public void UserToggled() => _manual = true;
}
