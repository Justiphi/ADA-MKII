using ADA_MKII_Core;

namespace ADA_MKII_Server.Endpoints;

/// <summary>
/// Hands a phone the ADA app and this server's address. ADA Setup shows the page
/// as a QR code.
///
/// Anonymous, because a phone has no account until it has the app. It reveals only
/// that ADA is here, and the app itself is published anyway.
/// </summary>
public static class PhoneEndpoints
{
    /// <param name="app">Where to map the endpoints.</param>
    /// <param name="appPath">The Android package to hand out. Without one, nothing is mapped.</param>
    public static IEndpointRouteBuilder MapPhoneEndpoints(this IEndpointRouteBuilder app, string? appPath)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (string.IsNullOrWhiteSpace(appPath) || !File.Exists(appPath))
        {
            return app;
        }

        app.MapGet(ApiRoutes.Phone.Page, () => Results.Content(Page, "text/html; charset=utf-8"))
            .AllowAnonymous()
            .WithTags("Phone");

        app.MapGet(ApiRoutes.Phone.App, () => Results.File(
                appPath,
                "application/vnd.android.package-archive",
                "ADA.apk",
                enableRangeProcessing: true))
            .AllowAnonymous()
            .WithTags("Phone");

        return app;
    }

    // The link carries the address the browser actually used, which is the one
    // that is known to work from this phone.
    private const string Page =
        """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <meta name="color-scheme" content="dark">
          <title>Set up ADA on this phone</title>
          <style>
            body { margin: 0; background: #071019; color: #e6f2f8; font: 1.05rem/1.5 system-ui, sans-serif; }
            main { max-width: 26rem; margin: 0 auto; padding: 2rem 1.25rem; }
            h1 { font-size: 1.5rem; margin: 0 0 1.5rem; }
            ol { list-style: none; margin: 0; padding: 0; }
            li { padding: 1.25rem 0; border-top: 1px solid rgba(140, 200, 230, .16); }
            h2 { font-size: 1.05rem; margin: 0 0 .25rem; }
            p { margin: 0 0 1rem; color: #85a3b4; }
            a { display: block; padding: .9rem; border-radius: .5rem; text-align: center; font-weight: 600;
                text-decoration: none; background: #7fd4f5; color: #071019; }
          </style>
        </head>
        <body>
          <main>
            <h1>Set up ADA on this phone</h1>
            <ol>
              <li>
                <h2>1. Install the app</h2>
                <p>Open the file once it has downloaded. Android asks you to allow installing from your browser the first time.</p>
                <a href="/phone/ADA.apk">Download ADA</a>
              </li>
              <li>
                <h2>2. Connect it to your PC</h2>
                <p>Come back here after installing. This opens ADA with your PC's address filled in, ready for your username and password.</p>
                <a id="connect" href="#">Open ADA</a>
              </li>
            </ol>
          </main>
          <script>
            document.getElementById('connect').href = 'ada://connect?address=' + encodeURIComponent(location.origin);
          </script>
        </body>
        </html>
        """;
}
