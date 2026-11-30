namespace UniHome.Application.Identity.Exceptions;

/// <summary>
/// La cuenta cambió entre la lectura y la escritura. Se rechaza la escritura
/// obsoleta para que una confirmación, edición o perfil no pueda sobrescribir
/// una suspensión, eliminación o cambio de contraseña concurrente.
/// </summary>
public sealed class AccountConcurrencyException : Exception
{
    public AccountConcurrencyException()
        : base("La cuenta cambió durante la operación.")
    {
    }
}
