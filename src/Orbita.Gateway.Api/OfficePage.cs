using Microsoft.Extensions.FileProviders;

namespace Orbita.Gateway.Api;

/// <summary>Serve a página da Frente Office (<c>web/office/</c>, copiada para <c>office/</c> na saída) em <c>/office/</c>, sem exigir token.</summary>
internal static class OfficePage
{
    public const string RequestPath = "/office";

    public static IApplicationBuilder UseOfficePage(this IApplicationBuilder app)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "office");
        if (!File.Exists(Path.Combine(dir, "index.html")))
            throw new InvalidOperationException($"A página do Office não está na saída do build ({dir}). Confira se web/office/index.html existe.");

        var files = new PhysicalFileProvider(dir);
        // UseDefaultFiles reescreve /office/ para /office/index.html; UseStaticFiles responde.
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files, RequestPath = RequestPath });
        return app.UseStaticFiles(new StaticFileOptions { FileProvider = files, RequestPath = RequestPath });
    }
}
