using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;

namespace DeskControl;

public sealed class Preview : IPreview
{
    private const string Container = "System.Devices.ContainerId";
    private static readonly Guid Computer = new("00000000-0000-0000-ffff-ffffffffffff");
    private readonly object _gate = new();
    private Session? _current;
    private bool _disposed;
    public event Action<string>? Failed;

    public async Task<IReadOnlyList<Camera>> ListAsync()
    {
        lock (_gate) ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetVideoCaptureSelector(), [Container]);
            return devices.Where(d => d.IsEnabled)
                .Select(d => new Camera(d.Id, d.Name, IsExternal(d)))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();
        }
        catch (Exception ex)
        {
            throw CameraError(ex);
        }
    }

    // Built-in webcams can also use USB. Check the physical enclosure and device container.
    private static bool IsExternal(DeviceInformation device)
    {
        if (device.EnclosureLocation is { Panel: not Panel.Unknown }) return false;
        if (device.Properties.TryGetValue(Container, out var value) && value is Guid id && id != Guid.Empty)
            return id != Computer;

        return device.Name.Contains("C505", StringComparison.OrdinalIgnoreCase) ||
            (device.Id.Contains(@"\usb#", StringComparison.OrdinalIgnoreCase) &&
             !new[] { "integrated", "internal", "built-in", "USB FHD UVC" }
                 .Any(name => device.Name.Contains(name, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task StartAsync(string id, Action<BitmapSource> frame)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(frame);
        Session session;
        Session? previous;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            session = new Session(frame, SynchronizationContext.Current, EndSession);
            previous = _current;
            _current = session;
        }
        previous?.Close();

        try
        {
            await session.OpenAsync(id).WaitAsync(TimeSpan.FromSeconds(20), session.Token);
            lock (_gate)
            {
                if (_current != session || session.Failure != null)
                    throw new OperationCanceledException(session.Token);
                session.Token.ThrowIfCancellationRequested();
                session.Started = true;
            }
        }
        catch (Exception ex)
        {
            bool canceled = session.Token.IsCancellationRequested;
            EndSession(session);
            if (session.Failure is { } failure) throw CameraError(failure);
            if (canceled) throw new OperationCanceledException(session.Token);
            throw CameraError(ex);
        }
    }

    public void Stop() => Stop(false);
    public void Dispose() => Stop(true);

    private void EndSession(Session session)
    {
        lock (_gate)
        {
            if (_current == session)
            {
                _current = null;
                if (session.Started && session.Failure != null)
                    Failed?.Invoke(CameraError(session.Failure).Message);
            }
        }
        session.Close();
    }

    private void Stop(bool dispose)
    {
        Session? session;
        lock (_gate)
        {
            _disposed |= dispose;
            session = _current;
            _current = null;
        }
        session?.Close();
    }

    private static InvalidOperationException CameraError(Exception error)
    {
        string message = error switch
        {
            UnauthorizedAccessException or { HResult: unchecked((int)0x80070005) } =>
                "Camera access denied. Allow desktop apps in Windows Settings → Privacy & security → Camera.",
            { HResult: unchecked((int)0x80070020) or unchecked((int)0x800700AA) or
                unchecked((int)0xC00D3704) or unchecked((int)0xC00D3EA3) } =>
                "Camera busy. Close other apps using it and try again.",
            TimeoutException => "Camera timed out. Check its connection and close other camera apps.",
            InvalidOperationException => error.Message,
            _ => $"Camera unavailable. Check its connection and try again (0x{error.HResult:X8})."
        };
        return new InvalidOperationException(message, error);
    }

    private sealed class Session(Action<BitmapSource> frame, SynchronizationContext? context, Action<Session> end)
    {
        private readonly object _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly TaskCompletionSource _firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private MediaCapture? _capture;
        private MediaFrameReader? _reader;
        private byte[] _pixels = [];
        private int _pending;
        private long _nextFrame;
        public CancellationToken Token => _stop.Token;
        public volatile bool Started;
        public Exception? Failure { get; private set; }

        public async Task OpenAsync(string id)
        {
            // Never let an empty, stale or unknown ID select the system default.
            var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetVideoCaptureSelector()).AsTask(Token);
            Token.ThrowIfCancellationRequested();
            if (!devices.Any(d => d.IsEnabled && d.Id == id))
                throw new InvalidOperationException("Camera unavailable. Reconnect it or select another camera.");

            MediaCapture capture;
            lock (_gate)
            {
                Token.ThrowIfCancellationRequested();
                _capture = capture = new MediaCapture();
                capture.Failed += OnFailed;
            }
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu
            }).AsTask(Token);
            Token.ThrowIfCancellationRequested();

            var source = capture.FrameSources.Values
                .Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color &&
                            s.Info.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord)
                .OrderByDescending(s => s.Info.MediaStreamType == MediaStreamType.VideoPreview)
                .FirstOrDefault() ?? throw new InvalidOperationException("Camera has no usable color video stream.");

            var reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            lock (_gate)
            {
                // Creation can finish after Stop has already closed the capture.
                if (Token.IsCancellationRequested)
                {
                    reader.Dispose();
                    return;
                }
                _reader = reader;
                reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
                reader.FrameArrived += OnFrame;
            }
            var status = await reader.StartAsync().AsTask(Token);
            if (status != MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException(status switch
                {
                    MediaFrameReaderStartStatus.ExclusiveControlNotAvailable => "Camera busy. Close other camera apps.",
                    MediaFrameReaderStartStatus.OutputFormatNotSupported => "Camera preview format is unsupported.",
                    _ => "Camera unavailable. Check its connection and close other camera apps."
                });
            await _firstFrame.Task.WaitAsync(Token);
        }

        private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            if (Token.IsCancellationRequested || Interlocked.Exchange(ref _pending, 1) != 0) return;
            try
            {
                long now = Environment.TickCount64;
                if (now < _nextFrame)
                {
                    Volatile.Write(ref _pending, 0);
                    return;
                }
                using var reference = sender.TryAcquireLatestFrame();
                using var bitmap = reference?.VideoMediaFrame?.SoftwareBitmap;
                if (bitmap == null)
                {
                    Volatile.Write(ref _pending, 0);
                    return;
                }
                _nextFrame = now + 66;
                int size = checked(bitmap.PixelWidth * bitmap.PixelHeight * 4);
                if (_pixels.Length != size) _pixels = new byte[size];
                var image = FreezeFrame(bitmap, _pixels);
                _firstFrame.TrySetResult();
                if (context == null) ThreadPool.QueueUserWorkItem(_ => Deliver(image));
                else context.Post(_ => Deliver(image), null);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void Deliver(BitmapSource image)
        {
            try
            {
                if (!Token.IsCancellationRequested) frame(image);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
            finally
            {
                Volatile.Write(ref _pending, 0);
            }
        }

        private void OnFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
            Fail(new COMException(args.Message, unchecked((int)args.Code)));

        private void Fail(Exception ex)
        {
            if (Token.IsCancellationRequested) return;
            Failure = ex;
            // Release native resources outside the driver's callback.
            _ = Task.Run(() => end(this));
        }

        public void Close()
        {
            MediaFrameReader? reader;
            MediaCapture? capture;
            lock (_gate)
            {
                if (Token.IsCancellationRequested) return;
                Release(_stop.Cancel);
                reader = _reader;
                capture = _capture;
                _reader = null;
                _capture = null;
            }
            if (reader != null)
            {
                Release(() => reader.FrameArrived -= OnFrame);
                Release(reader.Dispose);
            }
            if (capture != null)
            {
                Release(() => capture.Failed -= OnFailed);
                Release(capture.Dispose);
            }
        }

        private static void Release(Action release)
        {
            try { release(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }

    private static BitmapSource FreezeFrame(SoftwareBitmap bitmap, byte[] pixels)
    {
        bitmap.CopyToBuffer(pixels.AsBuffer());
        // BGRA camera frames can have an undefined alpha channel. Preserve the native aspect ratio.
        var image = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96,
            PixelFormats.Bgr32, null, pixels, bitmap.PixelWidth * 4);
        image.Freeze();
        return image;
    }
}


