using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using ADA_MKII_Core;
using ADA_MKII_Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using QRCoder;

namespace ADA_MKII_DataManager.Setup;

/// <summary>
/// Takes somebody from a fresh installation to a working ADA: database, account,
/// AI service and phone. Safe to run again at any time, which is also how an
/// update brings the database up to date.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "A window is not disposed. Everything it owns is, when it closes.")]
public partial class SetupWindow : Window
{
    public const string Argument = "--setup";

    private const int MinimumPassword = 8;

    private static readonly Brush ErrorBrush = Frozen(0xFF, 0x9C, 0x8C);
    private static readonly Brush TextBrush = Frozen(0xE6, 0xF2, 0xF8);
    private static readonly Brush CurrentBrush = Frozen(0x16, 0x31, 0x42);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<Button, (string Title, UIElement Page)> _steps;
    private readonly HashSet<Button> _done = [];

    private ServiceProvider? _services;
    private ServerSettings? _settings;
    private AiProvider _provider = AiProvider.All[0];
    private bool _busy;

    public SetupWindow()
    {
        InitializeComponent();

        _steps = new Dictionary<Button, (string, UIElement)>
        {
            [ServerStep] = ("This PC", ServerPage),
            [AccountStep] = ("Your account", AccountPage),
            [AiStep] = ("AI service", AiPage),
            [PhoneStep] = ("Your phone", PhonePage),
            [DoneStep] = ("Ready", DonePage),
        };

        foreach (var provider in AiProvider.All)
        {
            var choice = new RadioButton
            {
                Content = new TextBlock { Text = $"{provider.Name}: {provider.Description}", TextWrapping = TextWrapping.Wrap },
                IsChecked = provider == _provider,
            };

            System.Windows.Automation.AutomationProperties.SetName(choice, provider.Name);
            choice.Checked += (_, _) => Choose(provider);
            Providers.Children.Add(choice);
        }

        Choose(_provider);
        Show(ServerStep);

        if (LocalDatabase.IsInstalled)
        {
            ServerExplanation.Visibility = Visibility.Collapsed;
        }

        Loaded += async (_, _) => await ContinueAsync();
        Closed += (_, _) =>
        {
            _closing.Cancel();
            _services?.Dispose();
            _http.Dispose();
        };
    }

    /// <summary>On a PC that was set up before, applies any update and goes straight to the end.</summary>
    private async Task ContinueAsync()
    {
        if (File.Exists(Installation.SettingsFile) && LocalDatabase.IsInstalled)
        {
            await RunAsync("Bringing ADA up to date…", SetUpServerAsync);
        }
    }

    private async void OnServer(object sender, RoutedEventArgs e) =>
        await RunAsync("Setting up the database. This takes a few minutes the first time…", async ct =>
        {
            if (!LocalDatabase.IsInstalled && await InstallDatabaseAsync(ct))
            {
                return;
            }

            try
            {
                await SetUpServerAsync(ct);
            }
            catch (SetupException) when (!_done.Contains(ServerStep))
            {
                // LocalDB may have come with something else, on a drive it cannot use.
                if (!await InstallDatabaseAsync(ct))
                {
                    throw;
                }
            }
        });

    /// <summary>True when the drive has to be dealt with before anything else.</summary>
    private async Task<bool> InstallDatabaseAsync(CancellationToken cancellationToken)
    {
        var exitCode = await LocalDatabase.RunElevatedAsync(LocalDatabase.InstallArgument, cancellationToken);

        if (exitCode == LocalDatabase.ExitDriveNeedsFix)
        {
            ServerPage.Visibility = Visibility.Collapsed;
            DrivePage.Visibility = Visibility.Visible;
            return true;
        }

        return exitCode == 0
            ? false
            : throw new SetupException(
                $"The database could not be installed (code {exitCode}). Check this PC's internet connection, then try again.");
    }

    private async void OnFixDrive(object sender, RoutedEventArgs e) =>
        await RunAsync("Changing the setting…", async ct =>
        {
            if (await LocalDatabase.RunElevatedAsync(LocalDatabase.FixDriveArgument, ct) != 0)
            {
                throw new SetupException("Windows did not accept the setting. Try again.");
            }

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce");
            key.SetValue("ADA Setup", $"\"{Environment.ProcessPath}\" {Argument}");

            DriveButton.Visibility = Visibility.Collapsed;
            Say("Done. Save your work and restart this PC. Setup carries on by itself afterwards.");
        });

    private async Task SetUpServerAsync(CancellationToken cancellationToken)
    {
        var settings = ServerSettings.Load(Installation.SettingsFile);
        settings.ApplyInstallation(Installation.LogFolder, Installation.PhoneApp);

        await LocalDatabase.UpdateAsync(settings.ConnectionString!, Installation.BackupFile, cancellationToken);

        // Saved only now: its presence is what says that this PC was set up.
        settings.Save();
        _settings = settings;

        await ServerControl.RestartAsync(cancellationToken);
        ServerControl.StartWithWindows();

        _services?.Dispose();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddAdaDataAdmin(settings.ConnectionString!);
        services.AddSingleton<AdminService>();
        _services = services.BuildServiceProvider();

        _done.Add(ServerStep);

        var accounts = await _services.GetRequiredService<AdminService>().ListAccountsAsync(cancellationToken);

        if (accounts.Count > 0)
        {
            _done.Add(AccountStep);
            AccountExplanation.Text = accounts.Count == 1
                ? $"There is already an account here, {accounts[0].Username}. You can add another, with its own notes and calendar."
                : $"There are already {accounts.Count} accounts here. You can add another, with its own notes and calendar.";
        }

        if (settings.DefaultProvider is not null)
        {
            _done.Add(AiStep);
        }

        if (Tailscale.IsInstalled)
        {
            await ShowPhoneIfConnectedAsync(cancellationToken);
        }

        Next();
        Say(string.Empty);
    }

    private async void OnCreateAccount(object sender, RoutedEventArgs e) =>
        await RunAsync("Creating your account…", async ct =>
        {
            if (string.IsNullOrWhiteSpace(Username.Text))
            {
                throw new SetupException("Choose a username.");
            }

            if (Password.Password.Length < MinimumPassword)
            {
                throw new SetupException($"The password needs at least {MinimumPassword} characters.");
            }

            if (Password.Password != PasswordAgain.Password)
            {
                throw new SetupException("The two passwords are different.");
            }

            var admin = _services!.GetRequiredService<AdminService>();

            if (await admin.CreateAccountAsync(Username.Text, DisplayName.Text, Password.Password, ct) is null)
            {
                throw new SetupException("That username is taken. Choose another.");
            }

            Password.Clear();
            PasswordAgain.Clear();
            _done.Add(AccountStep);
            Next();
            Say("Account created.");
        });

    private void Choose(AiProvider provider)
    {
        _provider = provider;
        KeyFields.Visibility = provider.NeedsKey ? Visibility.Visible : Visibility.Collapsed;
        KeyLink.NavigateUri = provider.KeyPage;
        KeyLinkText.Text = $"Get a key from {provider.Name}";
        ApiKey.Clear();
        ModelFields.Visibility = Visibility.Collapsed;
        Model.ItemsSource = null;
        Model.Text = string.Empty;
    }

    private async void OnConnectAi(object sender, RoutedEventArgs e) =>
        await RunAsync($"Trying {_provider.Name}…", async ct =>
        {
            var key = _provider.NeedsKey ? ApiKey.Password.Trim() : null;

            if (_provider.NeedsKey && string.IsNullOrEmpty(key))
            {
                throw new SetupException($"Paste your {_provider.Name} key first.");
            }

            if (Model.ItemsSource is null)
            {
                var models = await _provider.ListModelsAsync(_http, key, ct);

                if (models.Count == 0)
                {
                    throw new SetupException(_provider.NeedsKey
                        ? $"{_provider.Name} offers this key no models."
                        : "Ollama has no models yet. Run \"ollama pull llama3.1\" first, or choose another service.");
                }

                Model.ItemsSource = models;
                Model.Text = _provider.Suggest(models) ?? string.Empty;
                ModelFields.Visibility = Visibility.Visible;
            }

            if (string.IsNullOrWhiteSpace(Model.Text))
            {
                Say("Choose a model, then press Connect again.");
                return;
            }

            var check = await _provider.CheckAsync(_http, key, Model.Text.Trim(), ct);

            _settings!.SetProvider(_provider, key, check);
            _settings.Save();
            await ServerControl.RestartAsync(ct);

            ApiKey.Clear();
            _done.Add(AiStep);
            Next();
            Say($"{_provider.Name} answered. ADA will use {check.Model}, and you can change that in her Settings.");
        });

    private void OnSkipAi(object sender, RoutedEventArgs e)
    {
        Show(PhoneStep);
        Say("Until you choose an AI service, ADA only repeats what you say.");
    }

    private async void OnConnectPhone(object sender, RoutedEventArgs e) =>
        await RunAsync("Connecting…", async ct =>
        {
            if (!Tailscale.IsInstalled)
            {
                Say("Installing Tailscale. Windows may ask for permission…");
                await InstallTailscaleAsync(ct);
            }

            var status = await Tailscale.GetStatusAsync(ct);

            if (!status.IsConnected)
            {
                Say("Sign in to Tailscale in your browser, then come back here.");
                await Tailscale.SignInAsync(OpenPage, ct);
                status = await Tailscale.GetStatusAsync(ct);
            }

            if (status.Address is null)
            {
                throw new SetupException("Tailscale is not connected yet. Open it from the icon by the clock, then try again.");
            }

            Say("If a Tailscale page opens, allow it there, then come back here.");
            await Tailscale.ShareServerAsync(OpenPage, ct);

            Say("Checking the connection. The first time takes up to a minute…");

            if (!await Tailscale.IsReachableAsync(status.Address, ct))
            {
                throw new SetupException(
                    $"ADA is shared as {status.Address.Host}, but did not answer there yet. Wait a minute, then press Connect again.");
            }

            ShowPhoneCode(status.Address);
            Say(string.Empty);
        });

    private static async Task InstallTailscaleAsync(CancellationToken cancellationToken)
    {
        // Part of Windows 11, and Tailscale's own package. Without it the user
        // downloads the same thing by hand.
        var winget = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");

        if (File.Exists(winget))
        {
            await ProgramOutput.RunAsync(
                winget,
                [
                    "install", "--id", "Tailscale.Tailscale", "--exact", "--source", "winget",
                    "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
                ],
                onLine: null,
                cancellationToken);
        }

        if (!Tailscale.IsInstalled)
        {
            OpenPage(Tailscale.DownloadPage);
            throw new SetupException("Install Tailscale from the page that just opened, then press Connect again.");
        }
    }

    private async Task ShowPhoneIfConnectedAsync(CancellationToken cancellationToken)
    {
        try
        {
            var status = await Tailscale.GetStatusAsync(cancellationToken);

            if (status.IsConnected && await Tailscale.IsReachableAsync(status.Address!, cancellationToken))
            {
                ShowPhoneCode(status.Address!);
            }
        }
        catch (SetupException)
        {
            // Not running just now. The phone step says what to do about it.
        }
    }

    private void ShowPhoneCode(Uri address)
    {
        var page = new Uri(address, ApiRoutes.Phone.Page);

        using var data = QRCodeGenerator.GenerateQrCode(page.AbsoluteUri, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        using var stream = new MemoryStream(code.GetGraphic(8));

        PhoneCode.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        PhoneAddress.Text = page.AbsoluteUri;
        PhoneConnect.Visibility = Visibility.Collapsed;
        PhoneReady.Visibility = Visibility.Visible;
        _done.Add(PhoneStep);
        Refresh();
    }

    private void OnPhoneDone(object sender, RoutedEventArgs e) => Show(DoneStep);

    private void OnSkipPhone(object sender, RoutedEventArgs e) => Show(DoneStep);

    private void OnOpenApp(object sender, RoutedEventArgs e) => Open(Installation.DesktopApp);

    private void OnOpenCompanion(object sender, RoutedEventArgs e)
    {
        Open(Installation.CompanionProgram);
        Say("Sign in to the companion, then turn on PC control in ADA under Settings.");
    }

    private async void OnStayAwake(object sender, RoutedEventArgs e) =>
        await RunAsync("Changing the power setting…", async ct =>
        {
            var awake = StayAwake.IsChecked == true;
            var powercfg = Path.Combine(Environment.SystemDirectory, "powercfg.exe");

            // 30 minutes is what Windows itself uses unless told otherwise.
            var result = await ProgramOutput.RunAsync(
                powercfg, ["/change", "standby-timeout-ac", awake ? "0" : "30"], onLine: null, ct);

            if (result.ExitCode != 0)
            {
                StayAwake.IsChecked = !awake;
                throw new SetupException("Windows did not allow that. You can change it in Settings > System > Power.");
            }

            Say(awake
                ? "This PC stays awake while plugged in. Closing a laptop's lid still puts it to sleep."
                : "This PC sleeps after 30 minutes again.");
        });

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        OpenPage(e.Uri);
        e.Handled = true;
    }

    private void OnStepClick(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Say(string.Empty);
            Show((Button)sender);
        }
    }

    /// <summary>The first step not yet done, or the end.</summary>
    private void Next() => Show(_steps.Keys.FirstOrDefault(step => step != DoneStep && !_done.Contains(step)) ?? DoneStep);

    private void Show(Button step)
    {
        DrivePage.Visibility = Visibility.Collapsed;

        foreach (var (button, (_, page)) in _steps)
        {
            page.Visibility = button == step ? Visibility.Visible : Visibility.Collapsed;
            button.Background = button == step ? CurrentBrush : Brushes.Transparent;
        }

        Summary.Text = (_done.Contains(AiStep), _done.Contains(PhoneStep)) switch
        {
            (true, true) => "Everything is set up. Talk to her here or on your phone.",
            (true, false) => "She is ready on this PC. Connect your phone whenever you like, from the list on the left.",
            (false, true) => "She still needs an AI service before she can answer. Choose one from the list on the left.",
            _ => "She still needs an AI service before she can answer, and your phone is not connected yet. Both are in the list on the left.",
        };

        Refresh();
    }

    private void Refresh()
    {
        foreach (var (button, (title, _)) in _steps)
        {
            button.Content = _done.Contains(button) ? $"✓  {title}" : title;

            // Everything else needs the database, and the end needs an account.
            button.IsEnabled = button == ServerStep
                || (_done.Contains(ServerStep) && (button != DoneStep || _done.Contains(AccountStep)));
        }
    }

    private async Task RunAsync(string message, Func<CancellationToken, Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        Busy.Visibility = Visibility.Visible;
        SetButtons(false);
        Say(message);

        try
        {
            await action(_closing.Token);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // The window is closing, so there is nobody to tell.
        }
#pragma warning disable CA1031 // Whatever went wrong, the person installing has to be told.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Say(ex.Message, isError: true);
        }
        finally
        {
            _busy = false;
            Busy.Visibility = Visibility.Hidden;
            SetButtons(true);
        }
    }

    private void SetButtons(bool enabled)
    {
        foreach (var button in new[] { ServerButton, DriveButton, AccountButton, AiButton, SkipAiButton, PhoneButton })
        {
            button.IsEnabled = enabled;
        }

        Providers.IsEnabled = enabled;
    }

    private void Say(string message, bool isError = false)
    {
        Status.Text = message;
        Status.Foreground = isError ? ErrorBrush : TextBrush;
    }

    private void Open(string program)
    {
        if (!File.Exists(program))
        {
            Say($"{Path.GetFileName(program)} is missing. Run the ADA installer again.", isError: true);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(program)! });
    }

    private static void OpenPage(Uri address)
    {
        using var process = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
    }

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
