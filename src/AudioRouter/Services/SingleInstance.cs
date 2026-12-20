namespace AudioRouter.Services;

public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\AudioRouter_SingleInstance";
    private const string EventName = @"Local\AudioRouter_Activate";

    private readonly Mutex _mutex;
    private readonly bool _ownsMutex;
    private readonly EventWaitHandle _event;
    private readonly Thread? _listener;
    private volatile bool _disposed;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _ownsMutex = createdNew;
        IsFirst = createdNew;
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

        if (IsFirst)
        {
            _listener = new Thread(Listen)
            {
                IsBackground = true,
                Name = "AudioRouter.SingleInstance",
            };
            _listener.Start();
        }
    }

    public bool IsFirst { get; }

    public event Action? ActivationRequested;

    public static void SignalExisting()
    {
        try
        {
            using var handle = EventWaitHandle.OpenExisting(EventName);
            handle.Set();
        }
        catch
        {
            // first instance is not listening
        }
    }

    private void Listen()
    {
        while (!_disposed)
        {
            try
            {
                if (_event.WaitOne(500) && !_disposed)
                {
                    ActivationRequested?.Invoke();
                }
            }
            catch
            {
                // shutting down
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _event.Set();
        }
        catch
        {
            // ignore
        }

        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // ignore
            }
        }

        _mutex.Dispose();
        _event.Dispose();
    }
}
