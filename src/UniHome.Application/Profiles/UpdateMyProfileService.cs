using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.Accounts;

namespace UniHome.Application.Profiles;

/// <summary>
/// Edición del perfil propio limitada a nombre completo y teléfono. El
/// identificador proviene siempre de la sesión autenticada, nunca del cuerpo.
/// No modifica correo, contraseña, fecha de nacimiento, género, permisos ni
/// universidad. La escritura conserva la concurrencia optimista de la cuenta.
/// </summary>
public sealed class UpdateMyProfileService
{
    private readonly IAccountRepository _accounts;

    public UpdateMyProfileService(IAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<OperationResult<Account>> UpdateAsync(
        Guid accountId,
        UpdateMyProfileCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!command.HasFullName && !command.HasPhone)
        {
            return OperationResult<Account>.ValidationFailed(
                "solicitud",
                "Indique al menos un campo editable: nombreCompleto o telefono.");
        }

        var account = await _accounts
            .FindByIdAsync(accountId, cancellationToken)
            .ConfigureAwait(false);

        if (account is null ||
            account.Status != AccountStatus.Active ||
            !account.IsEmailConfirmed)
        {
            return OperationResult<Account>.NotFound();
        }

        var originalFullName = account.FullName;
        var originalPhone = account.Phone;
        PhoneNumber? normalizedPhone = null;

        if (command.HasPhone)
        {
            try
            {
                normalizedPhone = command.Phone is null
                    ? null
                    : PhoneNumber.Create(command.Phone);
            }
            catch (ArgumentException exception)
            {
                return OperationResult<Account>.ValidationFailed(
                    "telefono",
                    exception.Message);
            }
        }

        if (command.HasFullName)
        {
            try
            {
                account.ChangeFullName(command.FullName);
            }
            catch (ArgumentException exception)
            {
                return OperationResult<Account>.ValidationFailed(
                    "nombreCompleto",
                    exception.Message);
            }
        }

        if (command.HasPhone)
        {
            account.ChangePhone(normalizedPhone);
        }

        var changed =
            !string.Equals(account.FullName, originalFullName, StringComparison.Ordinal) ||
            !Equals(account.Phone, originalPhone);

        if (!changed)
        {
            return OperationResult<Account>.Success(account);
        }

        try
        {
            await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountConcurrencyException)
        {
            return OperationResult<Account>.Conflict();
        }

        return OperationResult<Account>.Success(account);
    }
}
