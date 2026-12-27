using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.Runtime.InteropServices;

namespace FlickVox.Services;

public sealed class AudioPlaybackService : IDisposable
{
    readonly object _gate = new();
    IWavePlayer? _output;
    AudioFileReader? _reader;

    public bool IsPlaying
    {
        get { lock (_gate) return _output?.PlaybackState == PlaybackState.Playing; }
    }

    public TimeSpan CurrentTime => GetPosition().Current;
    public TimeSpan TotalTime => GetPosition().Total;

    public (TimeSpan Current, TimeSpan Total) GetPosition()
    {
        lock (_gate)
        {
            if (_reader is null || _output is null) return (TimeSpan.Zero, TimeSpan.Zero);
            try { return (_reader.CurrentTime, _reader.TotalTime); }
            catch (ObjectDisposedException) { return (TimeSpan.Zero, TimeSpan.Zero); }
        }
    }

    internal const string CallOutputUnavailable = "Choose an available My call output in Sound settings.";

    internal static bool IsCallOutputAvailable(string? endpointId)
    {
        if (string.IsNullOrWhiteSpace(endpointId)) return false;
        using var enumerator = new MMDeviceEnumerator();
        using var endpoint = FindCallOutput(enumerator, endpointId);
        return endpoint is not null;
    }

    static MMDevice? FindCallOutput(MMDeviceEnumerator enumerator, string endpointId)
    {
        MMDevice? endpoint = null;
        try
        {
            endpoint = enumerator.GetDevice(endpointId);
            if (endpoint.DataFlow == DataFlow.Render && endpoint.State == DeviceState.Active)
                return endpoint;
        }
        catch (COMException) { }
        catch (ArgumentException) { }
        endpoint?.Dispose();
        return null;
    }

    public async Task PlayAsync(string file, float volume, int device, CancellationToken ct,
        string? callEndpointId = null, Action? started = null)
    {
        Stop();
        ct.ThrowIfCancellationRequested();
        using var enumerator = callEndpointId is null ? null : new MMDeviceEnumerator();
        using var endpoint = enumerator is null ? null : FindCallOutput(enumerator, callEndpointId!)
            ?? throw new InvalidOperationException(CallOutputUnavailable);
        var reader = new AudioFileReader(file) { Volume = volume };
        IWavePlayer? output = null;
        try
        {
            output = endpoint is null
                ? new WaveOutEvent { DeviceNumber = device }
                : new WasapiOut(endpoint, AudioClientShareMode.Shared, true, 100);
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception is null) finished.TrySetResult();
                else finished.TrySetException(args.Exception);
            };
            output.Init(reader);
            lock (_gate) { _reader = reader; _output = output; }
            using var registration = ct.Register(Stop);
            ct.ThrowIfCancellationRequested();
            output.Play();
            started?.Invoke();
            await finished.Task.WaitAsync(ct);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_output, output))
                {
                    _output = null;
                    _reader = null;
                }
            }
            try { output?.Dispose(); }
            finally { reader.Dispose(); }
        }
    }

    public void Stop()
    {
        lock (_gate)
            _output?.Stop();
    }

    public void Dispose() => Stop();
}
