namespace UniHome.Application.Verification.AutoDecision;

/// <summary>
/// Configuración de la evaluación automática de expedientes (ML/OCR + respaldo
/// por tiempo máximo de espera). Desactivada por defecto en desarrollo/CI para
/// conservar las pruebas de decisión administrativa manual; se habilita en
/// producción mediante <c>Verification__AutoDecision__Enabled=true</c>.
/// </summary>
public sealed class VerificationAutoDecisionOptions
{
    public const string SectionName = "Verification:AutoDecision";
    public const int DefaultFallbackTimeoutSeconds = 180;
    public const int MinFallbackTimeoutSeconds = 10;
    public const int MaxFallbackTimeoutSeconds = 3600;
    public const int DefaultPollIntervalSeconds = 15;
    public const int MinPollIntervalSeconds = 5;
    public const int MaxPollIntervalSeconds = 300;

    public bool Enabled { get; set; }

    public int FallbackTimeoutSeconds { get; set; } = DefaultFallbackTimeoutSeconds;

    public int PollIntervalSeconds { get; set; } = DefaultPollIntervalSeconds;

    public bool RejectOnSuspiciousSignals { get; set; } = true;

    public TimeSpan EffectiveFallbackTimeout => TimeSpan.FromSeconds(
        Math.Clamp(
            FallbackTimeoutSeconds > 0 ? FallbackTimeoutSeconds : DefaultFallbackTimeoutSeconds,
            MinFallbackTimeoutSeconds,
            MaxFallbackTimeoutSeconds));

    public TimeSpan EffectivePollInterval => TimeSpan.FromSeconds(
        Math.Clamp(
            PollIntervalSeconds > 0 ? PollIntervalSeconds : DefaultPollIntervalSeconds,
            MinPollIntervalSeconds,
            MaxPollIntervalSeconds));

    public bool IsValid() =>
        FallbackTimeoutSeconds is >= MinFallbackTimeoutSeconds and <= MaxFallbackTimeoutSeconds &&
        PollIntervalSeconds is >= MinPollIntervalSeconds and <= MaxPollIntervalSeconds;
}
