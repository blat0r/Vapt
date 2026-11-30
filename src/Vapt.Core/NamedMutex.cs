using System.Security.AccessControl;
using System.Security.Principal;

namespace Vapt.Core;

/// <summary>
/// Cria mutex nomeado acessível ao mesmo usuário em processos elevados e não elevados.
/// Sem a ACL explícita, o mutex criado por um processo elevado só admite Administradores/SYSTEM
/// e o processo não elevado leva UnauthorizedAccessException.
/// </summary>
public static class NamedMutex
{
    public static Mutex Create(string name, out bool created)
    {
        var security = new MutexSecurity();
        var sid = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
        return MutexAcl.Create(false, name, out created, security);
    }
}
