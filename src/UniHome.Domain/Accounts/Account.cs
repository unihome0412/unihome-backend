namespace UniHome.Domain.Accounts;

/// <summary>
/// Agregado raíz de cuenta (HU-001, HU-012, ARQ-003). No contiene roles:
/// una cuenta es única y las capacidades se derivan de sus vínculos y autorizaciones.
/// </summary>
public sealed class Account
{
    public const int MinFullNameLength = 2;
    public const int MaxFullNameLength = 120;
    public const string DeletedDisplayName = "Cuenta eliminada";

    private readonly List<DateTimeOffset> _verificationResendAttempts;

    private Account(
        Guid id,
        string fullName,
        EmailAddress email,
        DateOnly birthDate,
        Gender gender,
        string passwordHash,
        PrivacyAcceptance privacyAcceptance,
        AccountStatus status,
        bool isEmailConfirmed,
        DateTimeOffset createdAt,
        DateTimeOffset? emailConfirmedAt,
        VerificationCode? emailVerification,
        IEnumerable<DateTimeOffset> verificationResendAttempts,
        DateTimeOffset? deletedAt,
        Guid? currentUniversityId,
        long version,
        PhoneNumber? phone)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

        Id = id;
        FullName = fullName;
        Email = email;
        BirthDate = birthDate;
        Gender = gender;
        PasswordHash = passwordHash;
        PrivacyAcceptance = privacyAcceptance;
        Status = status;
        IsEmailConfirmed = isEmailConfirmed;
        CreatedAt = createdAt;
        EmailConfirmedAt = emailConfirmedAt;
        EmailVerification = emailVerification;
        _verificationResendAttempts = [.. verificationResendAttempts];
        DeletedAt = deletedAt;
        CurrentUniversityId = currentUniversityId;
        Version = version;
        Phone = phone;
    }

    public Guid Id { get; }

    /// <summary>
    /// Versión optimista del documento. Las actualizaciones de cuenta compiten
    /// por esta versión para que una lectura obsoleta no pueda sobrescribir un
    /// cambio de estado, contraseña o verificación hecho por otra operación.
    /// </summary>
    public long Version { get; private set; }

    public string FullName { get; private set; }

    public EmailAddress Email { get; private set; }

    public DateOnly BirthDate { get; }

    public Gender Gender { get; }

    public string PasswordHash { get; private set; }

    public PrivacyAcceptance PrivacyAcceptance { get; }

    public AccountStatus Status { get; private set; }

    public bool IsEmailConfirmed { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset? EmailConfirmedAt { get; private set; }

    public VerificationCode? EmailVerification { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>
    /// HU-087: universidad actual de la cuenta, elegida desde el perfil o el
    /// mapa. Null hasta que la persona la fije por primera vez; M01 no
    /// persistía esta asociación antes de M13/Sprint 8.
    /// </summary>
    public Guid? CurrentUniversityId { get; private set; }

    /// <summary>
    /// Teléfono de contacto opcional en E.164. Las cuentas creadas antes de
    /// esta propiedad se leen con null y pueden seguir operando sin él.
    /// </summary>
    public PhoneNumber? Phone { get; private set; }

    public IReadOnlyList<DateTimeOffset> VerificationResendAttempts =>
        _verificationResendAttempts.AsReadOnly();

    public static Account Register(
        Guid id,
        string fullName,
        EmailAddress email,
        DateOnly birthDate,
        Gender gender,
        string passwordHash,
        PrivacyAcceptance privacyAcceptance,
        DateTimeOffset now)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("El identificador de la cuenta es obligatorio.", nameof(id));
        }

        if (email is null)
        {
            throw new ArgumentNullException(nameof(email));
        }

        if (privacyAcceptance is null)
        {
            throw new ArgumentNullException(nameof(privacyAcceptance));
        }

        var normalizedName = NormalizeFullName(fullName);

        if (birthDate == default || birthDate > DateOnly.FromDateTime(now.UtcDateTime))
        {
            throw new ArgumentException("La fecha de nacimiento debe ser una fecha pasada válida.", nameof(birthDate));
        }

        if (!Enum.IsDefined(gender))
        {
            throw new ArgumentException("El género indicado no es válido.", nameof(gender));
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException("El hash de contraseña es obligatorio.", nameof(passwordHash));
        }

        return new Account(
            id,
            normalizedName,
            email,
            birthDate,
            gender,
            passwordHash,
            privacyAcceptance,
            AccountStatus.Active,
            isEmailConfirmed: false,
            now,
            emailConfirmedAt: null,
            emailVerification: null,
            verificationResendAttempts: [],
            deletedAt: null,
            currentUniversityId: null,
            version: 1,
            phone: null);
    }

    public static Account Restore(
        Guid id,
        string fullName,
        EmailAddress email,
        DateOnly birthDate,
        Gender gender,
        string passwordHash,
        PrivacyAcceptance privacyAcceptance,
        AccountStatus status,
        bool isEmailConfirmed,
        DateTimeOffset createdAt,
        DateTimeOffset? emailConfirmedAt,
        VerificationCode? emailVerification,
        IEnumerable<DateTimeOffset> verificationResendAttempts,
        DateTimeOffset? deletedAt = null,
        Guid? currentUniversityId = null,
        long version = 1,
        PhoneNumber? phone = null)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("El identificador de la cuenta es obligatorio.", nameof(id));
        }

        if (email is null)
        {
            throw new ArgumentNullException(nameof(email));
        }

        if (privacyAcceptance is null)
        {
            throw new ArgumentNullException(nameof(privacyAcceptance));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentException("El estado de la cuenta no es válido.", nameof(status));
        }

        if (!Enum.IsDefined(gender))
        {
            throw new ArgumentException("El género indicado no es válido.", nameof(gender));
        }

        if (isEmailConfirmed != emailConfirmedAt.HasValue)
        {
            throw new ArgumentException("La confirmación de correo es inconsistente.", nameof(isEmailConfirmed));
        }

        return new Account(
            id,
            NormalizeFullName(fullName),
            email,
            birthDate,
            gender,
            passwordHash,
            privacyAcceptance,
            status,
            isEmailConfirmed,
            createdAt,
            emailConfirmedAt,
            emailVerification,
            verificationResendAttempts,
            deletedAt,
            currentUniversityId,
            version,
            phone);
    }

    /// <summary>
    /// Marca la versión confirmada por persistencia tras una actualización
    /// exitosa. Solo Infrastructure debe invocarlo.
    /// </summary>
    internal void MarkPersisted(long version)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(version, Version);
        Version = version;
    }

    /// <summary>
    /// Emite el primer verificador de correo. Se guarda únicamente su hash/HMAC.
    /// </summary>
    public void IssueEmailVerification(string codeHash, DateTimeOffset now)
    {
        if (IsEmailConfirmed)
        {
            throw new InvalidOperationException("La cuenta ya tiene el correo confirmado.");
        }

        if (EmailVerification is not null)
        {
            throw new InvalidOperationException("Ya existe un verificador emitido.");
        }

        EmailVerification = VerificationCode.Issue(codeHash, now);
    }

    /// <summary>
    /// Indica si procede un reenvío dentro de la ventana y el límite configurados.
    /// La verificación por IP corresponde a Application/Infrastructure.
    /// </summary>
    public bool CanResendEmailVerification(DateTimeOffset now)
    {
        if (IsEmailConfirmed || EmailVerification is null || EmailVerification.IsConsumed)
        {
            return false;
        }

        PruneResendAttempts(now);
        return _verificationResendAttempts.Count < VerificationCode.MaxResendsPerWindow;
    }

    public void ResendEmailVerification(string codeHash, DateTimeOffset now)
    {
        if (!CanResendEmailVerification(now))
        {
            throw new InvalidOperationException("No es posible reenviar el código en este momento.");
        }

        _verificationResendAttempts.Add(now);
        EmailVerification = VerificationCode.Issue(codeHash, now);
    }

    public EmailConfirmationResult ConfirmEmail(string protectedCode, DateTimeOffset now)
    {
        if (IsEmailConfirmed)
        {
            // Solo la repetición del mismo código recién consumido es idempotente.
            // Aceptar cualquier código aquí convertía este endpoint en un oráculo
            // de existencia/estado de cuenta frente a un código incorrecto.
            return EmailVerification is not null &&
                   EmailVerification.WasConsumedBy(protectedCode, now)
                ? EmailConfirmationResult.AlreadyConfirmed
                : EmailConfirmationResult.AlreadyUsed;
        }

        if (EmailVerification is null)
        {
            return EmailConfirmationResult.NotIssued;
        }

        var validation = EmailVerification.Validate(protectedCode, now);

        if (validation != CodeValidationResult.Valid)
        {
            if (validation == CodeValidationResult.Incorrect)
            {
                // Límite "por cuenta" de EP-M01-02: cada intento incorrecto cuenta,
                // incluso si todavía no alcanza el máximo (ver MaxConfirmationAttempts).
                EmailVerification.RegisterFailedAttempt();
            }

            return validation switch
            {
                CodeValidationResult.Expired => EmailConfirmationResult.ExpiredCode,
                CodeValidationResult.AlreadyUsed => EmailConfirmationResult.AlreadyUsed,
                _ => EmailConfirmationResult.IncorrectCode
            };
        }

        EmailVerification.Consume(now);
        IsEmailConfirmed = true;
        EmailConfirmedAt = now;

        return EmailConfirmationResult.Confirmed;
    }

    /// <summary>
    /// HU-006: sustituye el hash de contraseña. La validación de la política y la
    /// revocación de sesiones corresponden a Application/Infrastructure.
    /// </summary>
    public void ChangePassword(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException(
                "El hash de contraseña es obligatorio.",
                nameof(passwordHash));
        }

        PasswordHash = passwordHash;
    }

    /// <summary>
    /// HU-096: borrado lógico con anonimización de correo y nombre visible.
    /// Conserva el <see cref="Id"/> para que los historiales referenciales
    /// (chat, reparaciones, auditoría) nunca devuelvan nulos y libera el correo
    /// original para permitir un nuevo registro con las mismas credenciales sin
    /// colisionar con el índice único. Las sesiones activas se revocan aparte.
    /// </summary>
    public void Delete(DateTimeOffset now)
    {
        if (Status == AccountStatus.Deleted)
        {
            throw new InvalidOperationException("La cuenta ya está eliminada.");
        }

        Status = AccountStatus.Deleted;
        DeletedAt = now;
        FullName = DeletedDisplayName;
        Email = EmailAddress.Create($"deleted.{Id:N}@deleted.invalid");
        Phone = null;
        EmailVerification = null;
        _verificationResendAttempts.Clear();
    }

    /// <summary>HU-072 (M13): el administrador suspende la cuenta y revoca sus sesiones aparte.</summary>
    public void Suspend()
    {
        if (Status == AccountStatus.Deleted)
        {
            throw new InvalidOperationException("La cuenta está eliminada.");
        }

        if (Status == AccountStatus.Suspended)
        {
            throw new InvalidOperationException("La cuenta ya está suspendida.");
        }

        Status = AccountStatus.Suspended;
    }

    /// <summary>HU-072 (M13): el administrador reactiva una cuenta suspendida.</summary>
    public void Reactivate()
    {
        if (Status == AccountStatus.Deleted)
        {
            throw new InvalidOperationException("La cuenta está eliminada.");
        }

        if (Status == AccountStatus.Active)
        {
            throw new InvalidOperationException("La cuenta ya está activa.");
        }

        Status = AccountStatus.Active;
    }

    /// <summary>HU-087: fija la universidad actual, desde el perfil o el mapa.</summary>
    public void SetCurrentUniversity(Guid universityId)
    {
        if (universityId == Guid.Empty)
        {
            throw new ArgumentException("La universidad es obligatoria.", nameof(universityId));
        }

        CurrentUniversityId = universityId;
    }

    /// <summary>
    /// Edición del perfil propio: reutiliza la misma normalización y validación
    /// del nombre que el registro y la edición administrativa.
    /// </summary>
    public void ChangeFullName(string? fullName) => FullName = NormalizeFullName(fullName);

    /// <summary>
    /// Edición del perfil propio: asigna o elimina (null) el teléfono de
    /// contacto. El valor ya debe haber sido validado como E.164.
    /// </summary>
    public void ChangePhone(PhoneNumber? phone) => Phone = phone;

    /// <summary>
    /// HU-074 (M13): el administrador edita el nombre y el correo de la cuenta.
    /// Si el correo cambia, la confirmación anterior deja de ser válida: el
    /// nuevo correo nunca fue verificado y la cuenta vuelve a quedar sin
    /// confirmar (igual que un registro nuevo), para que la aplicación emita
    /// un verificador fresco. Devuelve si el correo cambió.
    /// </summary>
    public bool EditProfile(string? fullName, EmailAddress email)
    {
        ArgumentNullException.ThrowIfNull(email);

        FullName = NormalizeFullName(fullName);

        var emailChanged = !Email.Equals(email);
        Email = email;

        if (emailChanged)
        {
            IsEmailConfirmed = false;
            EmailConfirmedAt = null;
            EmailVerification = null;
            _verificationResendAttempts.Clear();
        }

        return emailChanged;
    }

    private void PruneResendAttempts(DateTimeOffset now)
    {
        var threshold = now - VerificationCode.ResendWindow;
        _verificationResendAttempts.RemoveAll(attempt => attempt <= threshold);
    }

    private static string NormalizeFullName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new ArgumentException("El nombre completo es obligatorio.", nameof(fullName));
        }

        var normalized = fullName.Trim();

        if (normalized.Length is < MinFullNameLength or > MaxFullNameLength ||
            normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"El nombre completo debe tener entre {MinFullNameLength} y {MaxFullNameLength} caracteres válidos.",
                nameof(fullName));
        }

        return normalized;
    }
}
