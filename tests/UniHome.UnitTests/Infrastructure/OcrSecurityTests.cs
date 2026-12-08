using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Infrastructure.Analysis;
using UniHome.Infrastructure.Configuration;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// Pruebas de aislamiento y límites del procesamiento documental. No simulan
/// resultados OCR: usan el ejecutable real configurado o el sistema operativo
/// para provocar fallos controlados.
/// </summary>
public sealed class OcrSecurityTests
{
    [Fact]
    public async Task LectorAcotado_DebeCortarSinConservarElExceso()
    {
        var content = new string('A', 5_000);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var result = await BoundedStreamReader.ReadAsync(reader, 1_000, CancellationToken.None);

        Assert.True(result.Truncated);
        Assert.Equal(1_000, result.Text.Length);
        Assert.All(result.Text, character => Assert.Equal('A', character));
    }

    [Fact]
    public async Task MotorOcrQueFalla_EliminaSuDirectorioTemporalAislado()
    {
        var executable = FailingExecutable();
        Assert.True(File.Exists(executable));

        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-ocr-security-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions
        {
            TesseractExecutablePath = executable!,
            TempDirectory = tempRoot,
            TesseractTimeoutSeconds = 10
        };
        var engine = new TesseractCliOcrEngine(
            Options.Create(options),
            NullLogger<TesseractCliOcrEngine>.Instance);

        try
        {
            var result = await engine.ReadAsync(
                [0x89, 0x50, 0x4E, 0x47],
                "image/png",
                CancellationToken.None);

            Assert.True(result.Failed);
            var operationRoot = Path.Combine(tempRoot, "unihome-ocr");
            Assert.True(Directory.Exists(operationRoot));
            Assert.Empty(Directory.EnumerateDirectories(operationRoot));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SolicitudesOcrConcurrentes_NoCompartenTemporalesNiEstado()
    {
        var executable = FailingExecutable();
        Assert.True(File.Exists(executable));

        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-ocr-concurrent-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions
        {
            TesseractExecutablePath = executable!,
            TempDirectory = tempRoot,
            TesseractTimeoutSeconds = 10
        };
        var engine = new TesseractCliOcrEngine(
            Options.Create(options),
            NullLogger<TesseractCliOcrEngine>.Instance);

        try
        {
            var tasks = Enumerable.Range(0, 8).Select(index =>
                engine.ReadAsync(
                    [(byte)index, 0x50, 0x4E, 0x47],
                    index % 2 == 0 ? "image/png" : "image/jpeg",
                    CancellationToken.None));

            var results = await Task.WhenAll(tasks);

            Assert.All(results, result =>
            {
                Assert.True(result.Available);
                Assert.True(result.Failed);
                Assert.Null(result.Text);
            });
            Assert.Empty(Directory.EnumerateDirectories(
                Path.Combine(tempRoot, "unihome-ocr")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ConfiguracionExterna_SobrescribeElTimeoutYLaRaizTemporal()
    {
        var executable = FailingExecutable();
        Assert.True(File.Exists(executable));

        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-ocr-config-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions
        {
            TesseractExecutablePath = executable!,
            TempDirectory = tempRoot,
            TesseractTimeoutSeconds = 17
        };

        Assert.True(options.IsValid());
        Assert.Equal(tempRoot, options.GetTempRoot());
        Assert.Equal(17, options.TesseractTimeoutSeconds);

        var engine = new TesseractCliOcrEngine(
            Options.Create(options),
            NullLogger<TesseractCliOcrEngine>.Instance);

        try
        {
            _ = await engine.ReadAsync([1, 2, 3], "image/png", CancellationToken.None);
            Assert.True(Directory.Exists(Path.Combine(tempRoot, "unihome-ocr")));
            Assert.Empty(Directory.EnumerateDirectories(
                Path.Combine(tempRoot, "unihome-ocr")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PdfRasterizadorAusente_NoCreaTemporalesNiInventaPaginas()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-pdf-security-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions
        {
            PdftoppmExecutablePath = Path.Combine(
                tempRoot,
                "no-existe",
                "pdftoppm.exe"),
            TempDirectory = tempRoot
        };
        var rasterizer = new PdfRasterizer(
            Options.Create(options),
            NullLogger<PdfRasterizer>.Instance);

        var result = await rasterizer.RasterizeAsync(
            "%PDF-1.4\n%%EOF"u8.ToArray(),
            CancellationToken.None);

        Assert.False(result.Available);
        Assert.False(result.Failed);
        Assert.Empty(result.Pages);
        Assert.False(Directory.Exists(tempRoot));
    }

    [Fact]
    public async Task PdfRasterizadorQueFalla_DevuelveErrorSinPaginas()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-pdf-failure-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions
        {
            PdftoppmExecutablePath = FailingExecutable()!,
            TempDirectory = tempRoot
        };
        var rasterizer = new PdfRasterizer(
            Options.Create(options),
            NullLogger<PdfRasterizer>.Instance);

        try
        {
            var result = await rasterizer.RasterizeAsync(
                "%PDF-1.4\n%%EOF"u8.ToArray(),
                CancellationToken.None);

            Assert.True(result.Available);
            Assert.True(result.Failed);
            Assert.Empty(result.Pages);
            Assert.Contains("error", result.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [UnixOnlyFact]
    public async Task TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"unihome-ocr-timeout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var script = Path.Combine(tempRoot, "slow-ocr.sh");
        await File.WriteAllTextAsync(script, "#!/bin/sh\nsleep 30\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                script,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var options = new DocumentAnalysisOptions
        {
            TesseractExecutablePath = script,
            TempDirectory = Path.Combine(tempRoot, "tmp"),
            TesseractTimeoutSeconds = 5
        };
        var engine = new TesseractCliOcrEngine(
            Options.Create(options),
            NullLogger<TesseractCliOcrEngine>.Instance);

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await engine.ReadAsync([1, 2, 3], "image/png", CancellationToken.None);
            stopwatch.Stop();

            Assert.True(result.Available);
            Assert.True(result.Failed);
            Assert.Contains("tiempo", result.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(20),
                $"El timeout no se aplicó: {stopwatch.Elapsed}.");
            Assert.Empty(Directory.EnumerateDirectories(
                Path.Combine(options.TempDirectory, "unihome-ocr")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static string? FailingExecutable() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "findstr.exe")
            : "/bin/false";
}

/// <summary>
/// Marca pruebas que requieren un shell Unix real (timeout de procesos). En
/// Windows se omiten y quedan pendientes de la ejecución Linux de CI.
/// </summary>
public sealed class UnixOnlyFactAttribute : FactAttribute
{
    public UnixOnlyFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Requiere Linux/macOS; se ejecuta en el job Linux de CI.";
        }
    }
}
