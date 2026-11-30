# Abre cada página do Vapt (build Debug x64, --elevated --page <tag>, sem clicar) e salva um PNG por página.
# Exemplo: .\scripts\capturar-paginas.ps1 -OutDir C:\temp\paginas -Pages cleanup,tweaks
param(
    [Parameter(Mandatory)][string]$OutDir,
    [string[]]$Pages = @('home','system','cleanup','tweaks','startup','turbo','memory','apps','debloat','disk','duplicates','network','usb','repair','sensors','bench','stress','oc','overlay','settings'),
    # Tamanho da janela em pixels (0 = o normal do app). Exemplo: -Width 800 -Height 500
    [int]$Width = 0,
    [int]$Height = 0,
    # Só no Início: PCs de exemplo (amd, intel, gamer, simples…) e a peça a abrir (cpu, gpu0…).
    [string[]]$Pc = @(),
    [string]$Peca = '',
    # Outros argumentos da prévia (--boasvindas, --corrigir).
    [string[]]$Extra = @(),
    # Também lista problemas de acessibilidade (só lê a árvore de automação; não clica em nada).
    [switch]$Auditar
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'src\Vapt.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\Vapt.exe'
# Nunca encerra um Vapt que não foi aberto por este script (pode ser o app instalado, no meio de uma operação).
if (Get-Process Vapt -ErrorAction SilentlyContinue) {
    Write-Host 'Já existe um Vapt aberto. Feche-o você mesmo e rode de novo; nada foi tocado.'
    exit 2
}
# Sem o driver, o app o instalaria sozinho ao abrir (mesma conferência do SensorHub.PawnIoInstalled).
if (-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) {
    Write-Host 'O PawnIO não está instalado e o Vapt o instalaria ao abrir. Nada foi tocado.'
    exit 2
}
New-Item -ItemType Directory -Force $OutDir | Out-Null
# A janela abre com o foco: uma tecla de quem está usando o PC poderia acionar um botão (limpar, aplicar...).
# Por isso ela é desabilitada assim que aparece, vai para trás e o foco volta para a janela anterior.
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CapturaNative {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr h, bool on);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
    // Como no medir.ps1: 2 = programa em tela cheia, 3 = Direct3D exclusivo, 4 = apresentação.
    public static bool TelaCheia() { int s; SHQueryUserNotificationState(out s); return s == 2 || s == 3 || s == 4; }
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint f);
}
"@
# Hash dos JSON do dono: capturar não pode mudar nada neles.
function Get-DadosHash {
    $h = @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Vapt') -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*.json*' } |
        Sort-Object Name | ForEach-Object { '{0}:{1}' -f $_.Name, (Get-FileHash $_.FullName).Hash })
    $h -join '|'
}
$dadosAntes = Get-DadosHash
if ($Auditar) { Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes }
function Test-Acesso([IntPtr]$janela, [string]$pagina) {
    $raiz = [System.Windows.Automation.AutomationElement]::FromHandle($janela)
    $area = $raiz.Current.BoundingRectangle
    $tudo = $raiz.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $n = 0
    foreach ($e in $tudo) {
        $c = $e.Current
        if (-not $c.IsKeyboardFocusable -or -not $c.IsControlElement) { continue }
        $n++
        $r = $c.BoundingRectangle
        $tipo = $c.ControlType.ProgrammaticName -replace 'ControlType.', ''
        $quem = "$tipo '$($c.Name)' $($c.AutomationId) [$($c.ClassName)]"
        if (-not $c.Name -and $tipo -notin 'Pane', 'Window', 'Custom', 'List', 'Group') { "${pagina}: sem nome: $quem" }
        if ($c.Name -match '^[-]+$') { "${pagina}: nome é um ícone: $quem" }
        if ($c.Name -match '^(Microsoft|Vapt|CommunityToolkit)\.') { "${pagina}: nome é um tipo: $quem" }
        if ($r.IsEmpty -or $c.IsOffscreen) { continue }
        if ($tipo -in 'Button', 'CheckBox', 'Hyperlink', 'ComboBox', 'TabItem', 'ListItem' -and ($r.Width -lt 24 -or $r.Height -lt 24)) { "${pagina}: alvo pequeno $([int]$r.Width)x$([int]$r.Height): $quem" }
        if ($r.Left -lt $area.Left - 1 -or $r.Right -gt $area.Right + 1) { "${pagina}: passa da borda: $quem" }
    }
    "${pagina}: $n controles"
}
$itens = if ($Pc.Count) { $Pc | ForEach-Object { @{ Nome = "home-$_$(if ($Peca) { "-$Peca" })"; Args = @('--elevated', '--page', 'home', '--pc', $_) } } } else { $Pages | ForEach-Object { @{ Nome = $_; Args = @('--elevated', '--page', $_) } } }
foreach ($item in $itens) {
    $page = $item.Nome
    $item.Args += $(if ($Extra) { $Extra } else { '--sem-boasvindas' })
    if ($Peca) { $item.Args += @('--peca', $Peca) }
    if ([CapturaNative]::TelaCheia()) { Write-Host "Há um programa em tela cheia; parei antes de '$page'."; exit 2 }
    $before = [CapturaNative]::GetForegroundWindow()
    $p = Start-Process $exe -ArgumentList $item.Args -PassThru
    try {
        $null = $p.Handle # guardado: o PID não é reaproveitado até o fim
        $sw = [Diagnostics.Stopwatch]::StartNew()
        do { Start-Sleep -Milliseconds 5; $p.Refresh(); $h = $p.MainWindowHandle } while ($h -eq [IntPtr]::Zero -and $sw.ElapsedMilliseconds -lt 15000)
        if ($h -eq [IntPtr]::Zero) { throw "A janela de '$page' não abriu." }
        [void][CapturaNative]::EnableWindow($h, $false)
        [void][CapturaNative]::SetWindowPos($h, [IntPtr]1, 0, 0, 0, 0, 0x13) # HWND_BOTTOM, sem mover, dimensionar ou ativar
        [void][CapturaNative]::SetForegroundWindow($before)
        Start-Sleep -Seconds 3 # o app define o próprio tamanho ao abrir
        if ($Width -and $Height) { [void][CapturaNative]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, $Width, $Height, 0x16) } # sem mover, ordenar ou ativar
        Start-Sleep -Seconds 4
        if ([CapturaNative]::IsWindowEnabled($h)) { throw "A janela de '$page' voltou a aceitar entrada; captura interrompida." }
        if ($Auditar) { Test-Acesso $h $page | Add-Content -Encoding utf8 (Join-Path $OutDir 'auditoria.txt') }
        & (Join-Path $PSScriptRoot 'shot.ps1') -ProcessId $p.Id -Out (Join-Path $OutDir "$page.png")
    }
    finally {
        # Só o processo aberto aqui, pelo handle dele; uma falha aparece em vez de deixar um Vapt para trás.
        if (-not $p.HasExited) {
            try { $p.Kill() } catch { if (-not $p.HasExited) { Write-Host "Não deu para fechar o Vapt de '$page' (PID $($p.Id)): $_"; throw } }
            if (-not $p.WaitForExit(5000)) { throw "O Vapt de '$page' (PID $($p.Id)) não fechou em 5 s. Feche-o você mesmo." }
        }
    }
    if ((Get-DadosHash) -ne $dadosAntes) { throw "Os arquivos de dados do Vapt mudaram ao abrir '$page'. Parei aqui." }
}
