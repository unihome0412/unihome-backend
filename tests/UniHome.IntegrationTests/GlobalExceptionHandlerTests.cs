using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using UniHome.Api.Errors;
using UniHome.Application.Identity.Exceptions;

namespace UniHome.IntegrationTests;

public sealed class GlobalExceptionHandlerTests
{
    [Fact]
    public async Task ConflictoDeCuenta_DebeResponder409ConDetalleSeguro()
    {
        var context = CreateContext();
        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            new AccountConcurrencyException(),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);

        using var document = JsonDocument.Parse(await ReadBodyAsync(context));
        Assert.Equal(409, document.RootElement.GetProperty("status").GetInt32());
        Assert.Contains(
            "La cuenta cambió",
            document.RootElement.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ErrorDeSolicitudNo500Ni409_DebeUsarDetalleNulo()
    {
        var context = CreateContext();
        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            new BadHttpRequestException("solicitud inválida", StatusCodes.Status400BadRequest),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);

        using var document = JsonDocument.Parse(await ReadBodyAsync(context));
        Assert.Equal(400, document.RootElement.GetProperty("status").GetInt32());
        Assert.False(document.RootElement.TryGetProperty("detail", out _));
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return await reader.ReadToEndAsync();
    }
}
