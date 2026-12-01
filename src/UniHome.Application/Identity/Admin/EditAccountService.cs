using UniHome.Application.AdminAudit;
using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.AdminAudit;
using UniHome.Domain.Accounts;

namespace UniHome.Application.Identity.Admin;

/// <summary>
/// EP-M13-03 (HU-074): el administrador edita el nombre y el correo de una
/// cuenta. Si el correo cambia, se emite y envía un verificador nuevo: el
/// correo nuevo nunca fue confirmado y no debe heredar la confirmación del
/// correo anterior.
/// </summary>
public sealed class EditAccountService
{
    private readonly IAccountRepository _accounts;
    private readonly ISystemClock _clock;
    private readonly IVerificationCodeGenerator _codeGenerator;
    private readonly IVerificationCodeProtector _codeProtector;
    private readonly IVerificationEmailSender _emailSender;
    private readonly AdminAuditRecorder _audit;

    public EditAccountService(
        IAccountRepository accounts,
        ISystemClock clock,
        IVerificationCodeGenerator codeGenerator,
        IVerificationCodeProtector codeProtector,
        IVerificationEmailSender emailSender,
        AdminAuditRecorder audit)
    {
        _accounts = accounts;
        _clock = clock;
        _codeGenerator = codeGenerator;
        _codeProtector = codeProtector;
        _emailSender = emailSender;
        _audit = audit;
    }

    public async Task<OperationResult<Account>> EditAsync(
        Guid callerAccountId,
        Guid targetAccountId,
        string? fullName,
        string? email,
        CancellationToken cancellationToken = default)
    {
        var account = await _accounts.FindByIdAsync(targetAccountId, cancellationToken).ConfigureAwait(false);

        if (account is null)
        {
            return OperationResult<Account>.NotFound();
        }

        EmailAddress normalizedEmail;

        try
        {
            normalizedEmail = EmailAddress.Create(email);
        }
        catch (ArgumentException exception)
        {
            return OperationResult<Account>.ValidationFailed("correo", exception.Message);
        }

        bool emailChanged;
        bool fullNameChanged;
        string? rawCode = null;
        var previousFullName = account.FullName;

        try
        {
            emailChanged = account.EditProfile(fullName, normalizedEmail);
            fullNameChanged = !string.Equals(account.FullName, previousFullName, StringComparison.Ordinal);
        }
        catch (ArgumentException exception)
        {
            var field = exception.ParamName == nameof(email) ? "correo" : "nombreCompleto";
            return OperationResult<Account>.ValidationFailed(field, exception.Message);
        }

        if (emailChanged)
        {
            rawCode = _codeGenerator.Generate();
            account.IssueEmailVerification(_codeProtector.Protect(rawCode), _clock.UtcNow);
        }

        try
        {
            await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateEmailException)
        {
            return OperationResult<Account>.ValidationFailed(
                "correo", "El correo ya está en uso por otra cuenta.");
        }
        catch (AccountConcurrencyException)
        {
            return OperationResult<Account>.Conflict();
        }

        if (emailChanged && rawCode is not null)
        {
            try
            {
                await _emailSender.SendAsync(normalizedEmail, rawCode, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // La cuenta y el verificador ya quedaron persistidos; el reenvío
                // manual (M01) sigue disponible si el correo no llega.
            }
        }

        var changedFields = new List<string>(2);

        if (emailChanged)
        {
            changedFields.Add("correo");
        }

        if (fullNameChanged)
        {
            changedFields.Add("nombre");
        }

        if (changedFields.Count > 0)
        {
            // Nunca se guardan los valores reales (correo/nombre viejo o
            // nuevo): la bitácora no debe convertirse en otra copia de datos
            // personales, solo qué campos cambiaron.
            await _audit
                .RecordAsync(
                    callerAccountId,
                    AdminAuditAction.CuentaEditada,
                    account.Id,
                    $"campos: {string.Join(", ", changedFields)}",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return OperationResult<Account>.Success(account);
    }
}
