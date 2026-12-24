using System.Diagnostics.CodeAnalysis;
using ADA_MKII_Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace ADA_MKII_Companion;

/// <summary>The icon by the clock: connection status, pause, permissions and sign-in.</summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly IServiceProvider _services;
    private readonly CompanionSettingsFile _settings;
    private readonly ServerLink _link;
    private readonly Icon _image = DrawIcon();
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _status = new("Starting") { Enabled = false };
    private readonly ToolStripMenuItem _pause = new("Pause");
    private readonly ToolStripMenuItem _account = new("Sign in…");
    private readonly SynchronizationContext _ui;

    private LinkState _state;
    private bool _dialogOpen;

    public TrayApp(IServiceProvider services)
    {
        _services = services;
        _settings = services.GetRequiredService<CompanionSettingsFile>();
        _link = services.GetRequiredService<ServerLink>();

        var permissions = new ToolStripMenuItem("What ADA can do…");
        var exit = new ToolStripMenuItem("Exit");
        permissions.Click += (_, _) => ShowPermissions();
        exit.Click += (_, _) => ExitThread();
        _pause.Click += (_, _) => TogglePause();
        _account.Click += async (_, _) => await ChangeAccountAsync();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([_status, new ToolStripSeparator(), permissions, _pause, _account, new ToolStripSeparator(), exit]);

        _icon = new NotifyIcon { Icon = _image, ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => ShowPermissions();

        // Creating a control above installed the Windows Forms context.
        _ui = SynchronizationContext.Current!;
        _link.Changed += (state, message) => _ui.Post(_ => Show(state, message), null);

        services.GetRequiredService<CommandRunner>().LookedAtScreen += () => _ui.Post(
            _ => _icon.ShowBalloonTip(3000, "ADA companion", "ADA just took a picture of this screen.", ToolTipIcon.Info),
            null);

        // Once the message loop is running, or the sign-in window would block it.
        _ui.Post(async _ => await BeginAsync(), null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _link.Dispose();
            _icon.Dispose();
            _image.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task BeginAsync()
    {
        if (await _services.GetRequiredService<ISessionStore>().GetTokenAsync(CancellationToken.None) is null)
        {
            Show(LinkState.SignedOut, "Not signed in");
            SignIn();
        }
        else
        {
            _link.Start();
        }
    }

    private void Show(LinkState state, string message)
    {
        // Only on the change: a dead token is reported once, not on every glance.
        if (state == LinkState.SignedOut && _state is LinkState.Connected or LinkState.Connecting)
        {
            _icon.ShowBalloonTip(5000, "ADA companion", "ADA no longer accepts this PC. Sign in again.", ToolTipIcon.Warning);
        }

        _state = state;
        _status.Text = message;

        // Windows limits the tooltip to 127 characters and throws beyond that.
        var tooltip = $"ADA companion: {message}";
        _icon.Text = tooltip.Length <= 127 ? tooltip : tooltip[..127];
        _pause.Text = state == LinkState.Paused ? "Resume" : "Pause";
        _pause.Enabled = state != LinkState.SignedOut;
        _account.Text = state == LinkState.SignedOut ? "Sign in…" : "Sign out";
    }

    private void TogglePause()
    {
        if (_state == LinkState.Paused)
        {
            _link.Start();
            return;
        }

        _link.Stop();
        Show(LinkState.Paused, "Paused. ADA cannot use this PC");
    }

    private async Task ChangeAccountAsync()
    {
        if (_state == LinkState.SignedOut)
        {
            SignIn();
            return;
        }

        _link.Stop();

        try
        {
            // Also revokes the token on the server, so this PC's copy is worthless.
            await _services.GetRequiredService<IAuthClient>().LogoutAsync(CancellationToken.None);
        }
        catch (ADA_MKII_Core.Client.AdaUnreachableException)
        {
            await _services.GetRequiredService<ISessionStore>().ClearAsync(CancellationToken.None);
        }

        Show(LinkState.SignedOut, "Not signed in");
    }

    private void SignIn() => WithDialog(() =>
    {
        using var form = new SignInForm(
            _services.GetRequiredService<IServerAddressProvider>(),
            _services.GetRequiredService<IAuthClient>);

        if (form.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        // The first time, show what was just agreed to rather than leaving it to be found.
        if (_settings.IsNew)
        {
            using var permissions = new PermissionsForm(_settings, WindowsDesktop.ListInstalledApps());
            permissions.ShowDialog();
        }

        _link.Start();
    });

    private void ShowPermissions() => WithDialog(() =>
    {
        using var form = new PermissionsForm(_settings, WindowsDesktop.ListInstalledApps());

        // Reconnecting is how the server learns what changed.
        if (form.ShowDialog() == DialogResult.OK && _state is not (LinkState.Paused or LinkState.SignedOut))
        {
            _link.Start();
        }
    });

    private void WithDialog(Action show)
    {
        if (_dialogOpen)
        {
            return;
        }

        _dialogOpen = true;

        try
        {
            show();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    [SuppressMessage("Reliability", "CA2000", Justification = "The icon lives as long as the process.")]
    private static Icon DrawIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        using var ring = new Pen(Color.FromArgb(0x4F, 0x8C, 0xFF), 4);
        using var core = new SolidBrush(Color.FromArgb(0x4F, 0x8C, 0xFF));

        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.DrawEllipse(ring, 3, 3, 26, 26);
        graphics.FillEllipse(core, 11, 11, 10, 10);

        return Icon.FromHandle(bitmap.GetHicon());
    }
}
