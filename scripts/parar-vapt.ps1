# Função usada por run.ps1 e pack.ps1 (dot-source): encerra só o Vapt que roda do exe informado
# (caminho completo idêntico). Nunca encerra por nome: o app instalado também é Vapt.exe e pode
# estar no meio de uma operação.
if (-not ('VaptNative' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class VaptNative {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    // Com acesso limitado (0x1000) o caminho sai até de um processo elevado; null = não deu para ler.
    public static string PathOf(int pid) {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try {
            var sb = new StringBuilder(32768);
            int n = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null;
        } finally { CloseHandle(h); }
    }
}
"@
}

function Stop-VaptFromPath([Parameter(Mandatory)][string]$Exe) {
    $full = [IO.Path]::GetFullPath($Exe)
    foreach ($p in @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($full)) -ErrorAction SilentlyContinue)) {
        $path = [VaptNative]::PathOf($p.Id)
        if (-not [string]::Equals($path, $full, [StringComparison]::OrdinalIgnoreCase)) {
            if (-not $p.HasExited) { Write-Host "Outro Vapt aberto (PID $($p.Id)) não foi tocado: $path" }
            continue
        }
        try {
            # O handle aberto impede que o PID seja reaproveitado entre esta conferência e o encerramento.
            $null = $p.Handle
            if (-not [string]::Equals([VaptNative]::PathOf($p.Id), $full, [StringComparison]::OrdinalIgnoreCase)) { continue }
            $p.Kill()
            if (-not $p.WaitForExit(5000)) { throw 'não terminou em 5 s' }
        }
        catch {
            if ($p.HasExited) { continue }
            throw "O Vapt desta pasta está aberto (PID $($p.Id)) e não deu para fechar (elevado?). Feche-o você mesmo e rode de novo. $_"
        }
    }
}
