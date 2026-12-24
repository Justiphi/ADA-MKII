using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Glasses;
using Android.App;
using Android.Content;
using IO.Github.Justiphi.Ada.Glasses;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_UI.Glasses;

/// <summary>
/// Rokid glasses, reached through Rokid's own app on this phone. That app owns the
/// Bluetooth connection; ADA asks it for a view on the lens and for the microphone,
/// and it asks the user once whether that is all right.
///
/// The view is what everything hangs on: the microphone works only while it is
/// open, and the wearer or Rokid's own assistant can close it at any time. So
/// <see cref="GlassesState.Ready"/> means exactly that it is open.
/// </summary>
public sealed partial class RokidGlasses : IGlasses
{
    /// <summary>The kit's native code exists for ARM only, which rules out emulators on a PC.</summary>
    private static readonly bool Runnable =
        OperatingSystem.IsAndroidVersionAtLeast(31) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(15);

    /// <summary>Sound flows even in silence, so a gap this long means that the stream has died without saying so.</summary>
    private static readonly TimeSpan AudioGap = TimeSpan.FromSeconds(10);

    private const int ApprovalRequest = 7200;
    private const string WantedKey = "ada.glasses.connected";
    private const string RedrawsFullyKey = "ada.glasses.redrawsFully";

    private static TaskCompletionSource<string?>? _approving;

    private readonly ILogger<RokidGlasses> _logger;
    private readonly Lock _gate = new();

    private RokidLink? _link;
    private string? _approval;
    private bool _wanted;
    private bool _hosted;
    private bool _near;
    private bool _open;
    private bool _opening;
    private bool _yielded;
    private GlassesScreen _screen = new("ADA", string.Empty);
    private Channel<short[]>? _audio;
    private bool _audioRunning;

    public RokidGlasses(ILogger<RokidGlasses> logger) => _logger = logger;

    public bool IsSupported => Runnable;

    public GlassesState State
    {
        get
        {
            lock (_gate)
            {
                return this switch
                {
                    { _wanted: false } => GlassesState.Off,
                    { _hosted: false } => GlassesState.Connecting,
                    { _near: true, _open: true } => GlassesState.Ready,
                    { _near: true, _opening: true } => GlassesState.Connecting,
                    _ => GlassesState.Waiting,
                };
            }
        }
    }

    public string? Problem { get; private set; }

    public int? Battery { get; private set; }

    public bool RedrawsFully
    {
        get => Preferences.Default.Get(RedrawsFullyKey, false);
        set => Preferences.Default.Set(RedrawsFullyKey, value);
    }

    public event Action? Changed;

    /// <summary>For the activity: Rokid's app answers there.</summary>
    public static void OnActivityResult(int requestCode, Result resultCode, Intent? answer)
    {
        if (requestCode == ApprovalRequest)
        {
            _approving?.TrySetResult(RokidLink.ReadApproval((int)resultCode, answer));
        }
    }

    public Task RestoreAsync(CancellationToken cancellationToken) =>
        IsSupported && Preferences.Default.Get(WantedKey, false) && State == GlassesState.Off
            ? ConnectAsync(cancellationToken)
            : Task.CompletedTask;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (!IsSupported)
        {
            return;
        }

        bool reopen;

        lock (_gate)
        {
            reopen = _hosted;
            _wanted = true;

            // Pressing the button overrules a wait for an assistant that never said it had finished.
            _yielded = false;
        }

        Say(null);

        if (reopen)
        {
            OpenView();
        }
        else if (!await ApproveAsync(cancellationToken))
        {
            return;
        }
        else
        {
            Preferences.Default.Set(WantedKey, true);
            Link();
        }

        _ = ComplainIfStuckAsync();
    }

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Preferences.Default.Set(WantedKey, false);
        RokidLink? link;

        lock (_gate)
        {
            _wanted = false;
            link = _link;
            _link = null;
            Forget();
        }

        Say(null);

        // Calls into another app, which may take their time.
        return link is null ? Task.CompletedTask : Task.Run(() =>
        {
            link.CloseView();
            link.Disconnect();
        }, cancellationToken);
    }

    public Task ShowAsync(GlassesScreen screen, CancellationToken cancellationToken)
    {
        RokidLink? link;

        lock (_gate)
        {
            _screen = screen;
            link = State == GlassesState.Ready ? _link : null;
        }

        return link is null ? Task.CompletedTask : Task.Run(() =>
        {
            var shown = RedrawsFully ? link.OpenView(RokidView.Open(screen)) : link.UpdateView(RokidView.Update(screen));

            if (!shown)
            {
                throw new InvalidOperationException("The glasses did not accept the text.");
            }
        }, cancellationToken);
    }

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The oldest goes first: sound from more than a few seconds ago is stale.
        var audio = Channel.CreateBounded<short[]>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
        RokidLink? link;

        lock (_gate)
        {
            link = State == GlassesState.Ready ? _link : null;
            _audio = audio;
            _audioRunning = false;
        }

        try
        {
            if (link is null || !await Task.Run(link.StartAudio, cancellationToken))
            {
                throw new InvalidOperationException("The glasses did not open their microphone.");
            }

            while (true)
            {
                short[] samples;

                try
                {
                    samples = await audio.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(AudioGap, cancellationToken);
                }
                catch (TimeoutException)
                {
                    // Not worth retrying where it is. Closing hands listening back to
                    // the phone, and the glasses get another chance when next put on.
                    OnViewGone("The glasses stopped sending sound. Press Open again to retry.");
                    throw new InvalidOperationException("The glasses stopped sending sound.");
                }
                catch (ChannelClosedException ex)
                {
                    throw new InvalidOperationException("The glasses' microphone was closed.", ex);
                }

                yield return samples;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_audio == audio)
                {
                    _audio = null;
                }
            }

            if (link is not null)
            {
                await Task.Run(link.StopAudio, CancellationToken.None);
            }
        }
    }

    /// <summary>Whether ADA may use the glasses. If not, or if the user left before answering, connecting is off again.</summary>
    private async Task<bool> ApproveAsync(CancellationToken cancellationToken)
    {
        string? approval = null;

        try
        {
            approval = await AskAsync(cancellationToken);
            _approval = approval;
            return approval is not null;
        }
        finally
        {
            if (approval is null)
            {
                lock (_gate)
                {
                    _wanted = false;
                }

                Changed?.Invoke();
            }
        }
    }

    /// <summary>The user's approval, or null with <see cref="Problem"/> saying why not.</summary>
    private async Task<string?> AskAsync(CancellationToken cancellationToken)
    {
        if (Platform.CurrentActivity is not { } activity)
        {
            Say("Open ADA on the phone and try again.");
            return null;
        }

        if (!RokidLink.HasHost(activity))
        {
            Say("Install or update the Hi Rokid app on this phone, and pair your glasses in it.");
            return null;
        }

        var approving = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _approving, approving)?.TrySetResult(null);

        var known = await MainThread.InvokeOnMainThreadAsync(() => RokidLink.Authorize(activity, ApprovalRequest));

        var approval = known is not null
            ? RokidLink.ReadApproval((int)Result.Ok, known)
            : await approving.Task.WaitAsync(cancellationToken);

        if (approval is null)
        {
            Say("Hi Rokid did not give ADA permission. Sign in to Hi Rokid, then connect again and allow the microphone.");
        }

        return approval;
    }

    private void Link()
    {
        if (_approval is not { } approval)
        {
            return;
        }

        var listener = new Listener(this);
        var link = new RokidLink(global::Android.App.Application.Context, listener);
        listener.Link = link;
        RokidLink? previous;

        lock (_gate)
        {
            previous = _link;
            _link = link;
            Forget();
        }

        previous?.Disconnect();

        if (!link.Connect(approval))
        {
            Say("Hi Rokid did not answer. Open it once, then connect again.");
        }
    }

    private void OpenView()
    {
        RokidLink? link;
        GlassesScreen screen;

        lock (_gate)
        {
            if (!_near || _open || _opening || _yielded || _link is null)
            {
                return;
            }

            _opening = true;
            link = _link;
            screen = _screen;
        }

        Changed?.Invoke();

        // Off the callback's thread: this calls back into the app that called us.
        _ = Task.Run(() =>
        {
            if (!link.OpenView(RokidView.Open(screen)))
            {
                OnViewGone("The glasses would not show ADA. Press Open again to retry.");
            }
        });
    }

    /// <summary>The kit reports success at each step or nothing at all, so silence has to be noticed here.</summary>
    private async Task ComplainIfStuckAsync()
    {
        await Task.Delay(SettleTime);

        if (State == GlassesState.Connecting && Problem is null)
        {
            lock (_gate)
            {
                _opening = false;
            }

            Say("The glasses are not answering. Check them in the Hi Rokid app, then disconnect and connect again.");
        }
    }

    private async Task RelinkAsync(RokidLink lost)
    {
        // Rokid's app being updated or cleared from memory. Gently: it may be a while.
        for (var wait = TimeSpan.FromSeconds(5); ; wait = TimeSpan.FromSeconds(Math.Min(wait.TotalSeconds * 2, 300)))
        {
            await Task.Delay(wait);

            lock (_gate)
            {
                if (!_wanted || _hosted || _link != lost)
                {
                    return;
                }
            }

            Link();
            lost = _link!;
        }
    }

    private void OnHost(bool connected)
    {
        RokidLink? lost;

        lock (_gate)
        {
            lost = !connected && _hosted ? _link : null;
            _hosted = connected;

            if (!connected)
            {
                Forget();
            }
        }

        Say(null);

        if (lost is not null)
        {
            _ = RelinkAsync(lost);
        }
    }

    private void OnGlasses(bool connected)
    {
        lock (_gate)
        {
            _near = connected;

            if (!connected)
            {
                CloseLocally();
            }
        }

        Say(null);
        OpenView();
    }

    private void OnViewOpened()
    {
        lock (_gate)
        {
            _open = true;
            _opening = false;
        }

        Say(null);
    }

    private void OnViewGone(string? problem)
    {
        lock (_gate)
        {
            CloseLocally();
        }

        Say(problem);
    }

    private void OnWorn(bool worn)
    {
        if (worn)
        {
            OpenView();
        }
    }

    /// <summary>Rokid's assistant and ADA cannot both have the glasses. It was asked for by name, so ADA waits.</summary>
    private void OnAssistant(bool active)
    {
        lock (_gate)
        {
            _yielded = active;
        }

        if (!active)
        {
            OpenView();
        }
    }

    private void OnAudio(byte[] data, int offset, int length) =>
        _audio?.Writer.TryWrite(RokidAudio.ToSamples(data, offset, length));

    private void OnAudioRunning(bool running)
    {
        lock (_gate)
        {
            // Stopping one capture may be reported after the next has started, so an
            // end counts only once this one is known to have begun.
            if (!running && _audioRunning)
            {
                _audio?.Writer.TryComplete();
            }

            _audioRunning = running;
        }
    }

    private void OnAudioFailed(int code, string? message)
    {
        LogFailure(_logger, "microphone", code, message);
        _audio?.Writer.TryComplete();
    }

    private void OnViewFailed(int code, string? message)
    {
        LogFailure(_logger, "lens", code, message);
        OnViewGone($"The glasses reported a problem showing ADA (code {code}). Press Open again to retry.");
    }

    /// <summary>Call with the gate held.</summary>
    private void Forget()
    {
        _hosted = _near = _yielded = false;
        Battery = null;
        CloseLocally();
    }

    /// <summary>Call with the gate held.</summary>
    private void CloseLocally()
    {
        _open = _opening = false;
        _audio?.Writer.TryComplete();
    }

    private void Say(string? problem)
    {
        Problem = problem;
        Changed?.Invoke();
    }

    [LoggerMessage(EventId = 7200, Level = LogLevel.Warning, Message = "The glasses' {Part} failed with code {Code}: {Reason}")]
    private static partial void LogFailure(ILogger logger, string part, int code, string? reason);

    /// <summary>Passes on what the kit reports, unless it comes from a connection since replaced.</summary>
    private sealed class Listener(RokidGlasses glasses) : Java.Lang.Object, RokidLink.IListener
    {
        public RokidLink? Link { get; set; }

        private bool Current => glasses._link is { } link && link == Link;

        public void OnHost(bool connected) => If(() => glasses.OnHost(connected));

        public void OnGlasses(bool connected) => If(() => glasses.OnGlasses(connected));

        public void OnBattery(int percent) => If(() =>
        {
            glasses.Battery = percent;
            glasses.Changed?.Invoke();
        });

        public void OnWorn(bool worn) => If(() => glasses.OnWorn(worn));

        public void OnAssistant(bool active) => If(() => glasses.OnAssistant(active));

        public void OnViewOpened() => If(glasses.OnViewOpened);

        public void OnViewClosed() => If(() => glasses.OnViewGone("ADA was closed on the glasses."));

        public void OnViewFailed(int code, string? message) => If(() => glasses.OnViewFailed(code, message));

        public void OnAudio(byte[]? data, int offset, int length)
        {
            if (data is not null && Current)
            {
                glasses.OnAudio(data, offset, length);
            }
        }

        public void OnAudioRunning(bool running) => If(() => glasses.OnAudioRunning(running));

        public void OnAudioFailed(int code, string? message) => If(() => glasses.OnAudioFailed(code, message));

        private void If(Action act)
        {
            if (Current)
            {
                act();
            }
        }
    }
}
