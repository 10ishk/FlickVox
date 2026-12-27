using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FlickVox.Infrastructure;

namespace FlickVox.Services;

public sealed class PiperSpeechService : IDisposable
{
    static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(5);
    const int MaxCachedAudioBytes = 16 * 1024 * 1024;
    const int MinValidWavBytes = 44;

    readonly VoiceManager _voices;
    readonly AudioPlaybackService _audio;
    readonly SettingsService _settings;
    readonly TimeSpan _idleTimeout;
    readonly object _gate = new();
    readonly object _workerLock = new();
    readonly SemaphoreSlim _singleSpeech = new(1, 1);
    readonly System.Threading.Timer _idleTimer;

    CancellationTokenSource? _active;
    PiperWorker? _worker;
    bool _workerBusy;
    bool _disposed;

    byte[]? _cachedAudio;
    string? _cachedVoice;
    double _cachedSpeed;

    public string? LastText { get; private set; }
    public event Action? LastMessageChanged;

    public bool IsWorkerAlive
    {
        get
        {
            lock (_workerLock)
                return _worker is { } w && !w.IsExited;
        }
    }

    public int? WorkerProcessId
    {
        get
        {
            lock (_workerLock)
                return _worker is { } w && !w.IsExited ? w.Process.Id : null;
        }
    }

    public PiperSpeechService(VoiceManager voices, AudioPlaybackService audio, SettingsService settings)
        : this(voices, audio, settings, DefaultIdleTimeout)
    {
    }

    internal PiperSpeechService(VoiceManager voices, AudioPlaybackService audio, SettingsService settings, TimeSpan idleTimeout)
    {
        _voices = voices;
        _audio = audio;
        _settings = settings;
        _idleTimeout = idleTimeout;
        _idleTimer = new System.Threading.Timer(_ => SpinDownIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public Task SpeakAsync(string text, Action<string>? status = null, int? outputDevice = null, string? callEndpointId = null) =>
        RunAsync(text, status, remember: true, repeat: false, outputDevice, callEndpointId);
    public Task PreviewAsync(string text, Action<string>? status = null, int? outputDevice = null, string? callEndpointId = null) =>
        RunAsync(text, status, remember: false, repeat: false, outputDevice, callEndpointId);
    public Task RepeatAsync(Action<string>? status = null, int? outputDevice = null, string? callEndpointId = null) =>
        LastText is { } text ? RunAsync(text, status, remember: true, repeat: true, outputDevice, callEndpointId) : Task.CompletedTask;

    async Task RunAsync(string text, Action<string>? status, bool remember, bool repeat, int? outputDevice, string? callEndpointId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(text)) return;
        var selectedDevice = outputDevice ?? _settings.Current.OutputDevice;

        var run = new CancellationTokenSource();
        lock (_gate)
        {
            _active?.Cancel();
            _active = run;
        }
        _audio.Stop();

        try
        {
            await _singleSpeech.WaitAsync(run.Token);
            try { await GenerateAndPlayAsync(text, run.Token, status, remember, repeat, selectedDevice, callEndpointId); }
            finally
            {
                try { _singleSpeech.Release(); }
                catch (ObjectDisposedException) { }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_active, run)) _active = null;
                run.Dispose();
            }
        }
    }

    async Task GenerateAndPlayAsync(string text, CancellationToken ct, Action<string>? status, bool remember, bool repeat,
        int outputDevice, string? callEndpointId)
    {
        ct.ThrowIfCancellationRequested();
        var voice = _settings.Current.VoiceId;
        if (!_voices.IsInstalled(voice))
            throw new InvalidOperationException("The selected Piper voice is not installed. Download it from Voice Manager first.");
        var piper = Path.Combine(AppDataPaths.Runtime, "piper", "piper.exe");
        if (!File.Exists(piper))
            throw new FileNotFoundException("Piper runtime is not installed.", piper);

        var wav = Path.Combine(Path.GetTempPath(), $"FlickVox-{Guid.NewGuid():N}.wav");
        SetSpeechActive(true);
        try
        {
            ct.ThrowIfCancellationRequested();
            var speed = _settings.Current.Speed;
            var cached = repeat && _cachedAudio is not null && _cachedVoice == voice && _cachedSpeed == speed;
            if (cached)
            {
                await File.WriteAllBytesAsync(wav, _cachedAudio!, ct);
            }
            else
            {
                status?.Invoke("Generating");
                if (!await TrySynthesizeWarmAsync(piper, voice, speed, text, wav, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    await SynthesizePerUtteranceAsync(piper, voice, speed, text, wav, ct);
                }

                if (remember)
                {
                    var size = new FileInfo(wav).Length;
                    _cachedAudio = size <= MaxCachedAudioBytes ? await File.ReadAllBytesAsync(wav, ct) : null;
                    _cachedVoice = voice;
                    _cachedSpeed = speed;
                    ct.ThrowIfCancellationRequested();
                    LastText = text;
                    LastMessageChanged?.Invoke();
                }
            }

            ct.ThrowIfCancellationRequested();
            await _audio.PlayAsync(wav, _settings.Current.Volume, outputDevice, ct, callEndpointId,
                () => status?.Invoke("Speaking"));
            ct.ThrowIfCancellationRequested();
            status?.Invoke("Ready");
        }
        finally
        {
            SetSpeechActive(false);
            if (File.Exists(wav))
            {
                try { File.Delete(wav); }
                catch (IOException) { }
            }
        }
    }

    async Task<bool> TrySynthesizeWarmAsync(string piper, string voice, double speed, string text, string wav, CancellationToken ct)
    {
        if (_disposed) return false;

        PiperWorker? worker = null;
        try
        {
            worker = EnsureWorker(piper, voice, speed);
            if (worker is null) return false;

            using var cancellation = ct.Register(() => TerminateWorker(worker));

            var payload = JsonSerializer.Serialize(new { text, output_file = wav });
            await worker.Process.StandardInput.WriteLineAsync(payload.AsMemory(), ct);
            await worker.Process.StandardInput.FlushAsync(ct);

            string? outputLine;
            while (true)
            {
                outputLine = await worker.Process.StandardOutput.ReadLineAsync(ct);
                if (outputLine is null)
                {
                    TerminateWorker(worker);
                    return false; // EOF: worker exited or crashed.
                }
                if (!string.IsNullOrWhiteSpace(outputLine)) break;
            }

            ct.ThrowIfCancellationRequested();
            if (!File.Exists(wav) || new FileInfo(wav).Length <= MinValidWavBytes)
            {
                TerminateWorker(worker);
                return false;
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            if (worker is not null) TerminateWorker(worker);
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            if (worker is not null) TerminateWorker(worker);
            return false;
        }
    }

    PiperWorker? EnsureWorker(string piper, string voice, double speed)
    {
        lock (_workerLock)
        {
            if (_disposed) return null;
            if (_worker is { } existing &&
                !existing.IsExited &&
                string.Equals(existing.Voice, voice, StringComparison.Ordinal) &&
                Math.Abs(existing.Speed - speed) < 0.0001)
            {
                return existing;
            }

            if (_worker is not null)
            {
                _worker.Dispose();
                _worker = null;
            }

            var lengthScale = (1.0 / Math.Clamp(speed, 0.25, 4.0)).ToString(CultureInfo.InvariantCulture);
            var args = $"--model \"{_voices.ModelPath(voice)}\" --length_scale {lengthScale} --json-input --output_dir \"{Path.GetTempPath().TrimEnd('\\')}\" --quiet";
            var utf8NoBom = new UTF8Encoding(false);
            var info = new ProcessStartInfo(piper, args)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = utf8NoBom,
                StandardOutputEncoding = utf8NoBom,
                StandardErrorEncoding = utf8NoBom,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            var process = Process.Start(info);
            if (process is null) return null;

            var worker = new PiperWorker(process, voice, speed);
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    worker.RecordError(e.Data);
            };
            process.BeginErrorReadLine();
            _worker = worker;
            return worker;
        }
    }

    void TerminateWorker(PiperWorker worker)
    {
        lock (_workerLock)
        {
            if (ReferenceEquals(_worker, worker)) _worker = null;
        }
        worker.Dispose();
    }

    void SetSpeechActive(bool active)
    {
        lock (_workerLock)
        {
            if (_disposed) return;
            _workerBusy = active;
            try
            {
                if (active)
                {
                    _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }
                else if (_worker is not null && !_worker.IsExited && _idleTimeout > TimeSpan.Zero)
                {
                    _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
                }
            }
            catch (ObjectDisposedException) { }
        }
    }

    void SpinDownIfIdle()
    {
        PiperWorker? toDispose = null;
        lock (_workerLock)
        {
            if (_disposed || _workerBusy || _worker is null) return;
            toDispose = _worker;
            _worker = null;
        }
        toDispose?.Dispose();
    }

    async Task SynthesizePerUtteranceAsync(string piper, string voice, double speed, string text, string wav, CancellationToken ct)
    {
        var lengthScale = (1.0 / Math.Clamp(speed, 0.25, 4.0)).ToString(CultureInfo.InvariantCulture);
        var args = $"--model \"{_voices.ModelPath(voice)}\" --output_file \"{wav}\" --length_scale {lengthScale}";
        var utf8NoBom = new UTF8Encoding(false);
        var info = new ProcessStartInfo(piper, args)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Piper.");
        using var cancellation = ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        });
        try
        {
            await process.StandardInput.WriteAsync(text.AsMemory(), ct);
            process.StandardInput.Close();
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Piper failed: " + await stderrTask);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
    }

    public void Stop()
    {
        lock (_gate) _active?.Cancel();
        _audio.Stop();
    }

    void OnProcessExit(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        PiperWorker? toDispose;
        lock (_workerLock)
        {
            if (_disposed) return;
            _disposed = true;
            _idleTimer.Dispose();
            toDispose = _worker;
            _worker = null;
        }
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        Stop();
        toDispose?.Dispose();
        _singleSpeech.Dispose();
    }

    sealed class PiperWorker : IDisposable
    {
        readonly Queue<string> _errors = new();
        readonly object _errLock = new();
        int _disposed;

        public Process Process { get; }
        public string Voice { get; }
        public double Speed { get; }

        public bool IsExited
        {
            get
            {
                try { return Process.HasExited; }
                catch (InvalidOperationException) { return true; }
            }
        }

        public PiperWorker(Process process, string voice, double speed) =>
            (Process, Voice, Speed) = (process, voice, speed);

        public void RecordError(string line)
        {
            lock (_errLock)
            {
                if (_errors.Count >= 16) _errors.Dequeue();
                _errors.Enqueue(line);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { Process.CancelErrorRead(); } catch { }
            try { if (!Process.HasExited) Process.Kill(entireProcessTree: true); } catch { }
            try { Process.Dispose(); } catch { }
        }
    }
}
