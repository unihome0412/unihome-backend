using System.Globalization;
using System.Text;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Analysis;

/// <summary>
/// Directorios temporales aislados por operación para OCR/rasterizado. La raíz es
/// configurable; el nombre se genera en el servidor y nunca proviene del cliente.
/// En sistemas Unix se restringe a lectura/escritura del propietario.
/// </summary>
internal static class AnalysisTemporaryDirectory
{
    public static string Create(string category, DocumentAnalysisOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentNullException.ThrowIfNull(options);

        var root = Path.Combine(options.GetTempRoot(), category);
        Directory.CreateDirectory(root);
        RestrictPermissions(root);

        var directory = Path.Combine(
            root,
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory);
        RestrictPermissions(directory);
        return directory;
    }

    public static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception)
        {
            // La limpieza temporal no debe alterar el resultado del análisis.
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception)
        {
            // Un sistema de archivos sin permisos POSIX no debe impedir el OCR.
        }
    }
}

/// <summary>
/// Lee una tubería de texto con un tope de memoria. Sigue drenando la tubería
/// después del tope para que el proceso hijo no se bloquee y pueda terminar.
/// </summary>
internal static class BoundedStreamReader
{
    private const int BufferSize = 8192;

    public static async Task<(string Text, bool Truncated)> ReadAsync(
        StreamReader reader,
        int maxCharacters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharacters);

        var builder = new StringBuilder(Math.Min(maxCharacters, BufferSize));
        var buffer = new char[BufferSize];
        var truncated = false;

        while (true)
        {
            var read = await reader
                .ReadAsync(buffer.AsMemory(), cancellationToken)
                .ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            var remaining = maxCharacters - builder.Length;

            if (remaining <= 0)
            {
                truncated = true;
                continue;
            }

            if (read > remaining)
            {
                truncated = true;
            }

            builder.Append(buffer, 0, Math.Min(read, remaining));
        }

        return (builder.ToString(), truncated);
    }
}
