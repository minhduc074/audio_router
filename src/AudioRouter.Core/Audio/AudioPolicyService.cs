using System.Runtime.InteropServices;
using AudioRouter.Core.Interop;

namespace AudioRouter.Core.Audio;

public enum AudioFlow
{
    Render = 0,
    Capture = 1,
}

public enum RoleScope
{
    All,
    Console,
    Multimedia,
    Communications,
}

// Wraps the undocumented Windows per-app default endpoint policy (the same mechanism the
// Windows 11 Volume Mixer uses). Must be called from a single COM apartment (the routing engine
// thread); the activation factory is cached and never re-activated per call.
public sealed class AudioPolicyService : IDisposable
{
    public const string MmDevApiToken = @"\\?\SWD#MMDEVAPI#";
    public const string RenderInterfaceSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    public const string CaptureInterfaceSuffix = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";

    private static readonly string[] CandidateClassNames =
    {
        "Windows.Media.Internal.AudioPolicyConfig",
        "Windows.Media.AudioPolicyConfig",
    };

    private static readonly Guid IidWin11 = new("ab3d4648-e242-459f-b02f-541c70306324");
    private static readonly Guid IidWin10 = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");
    private static readonly ERole[] AllRoles = { ERole.Console, ERole.Multimedia, ERole.Communications };

    private readonly bool _isWin11;
    private IAudioPolicyConfigFactoryWin11? _win11;
    private IAudioPolicyConfigFactoryWin10? _win10;
    private bool _probed;
    private bool _disposed;

    public AudioPolicyService()
    {
        _isWin11 = Environment.OSVersion.Version.Build >= 22000;
    }

    public bool IsAvailable
    {
        get
        {
            EnsureFactory();
            return _win11 is not null || _win10 is not null;
        }
    }

    public string? InitError { get; private set; }

    public string FactoryDescription { get; private set; } = "not initialized";

    public static string BuildPersistedId(string endpointId, AudioFlow flow)
    {
        var suffix = flow == AudioFlow.Render ? RenderInterfaceSuffix : CaptureInterfaceSuffix;
        return MmDevApiToken + endpointId + suffix;
    }

    // Extracts the MMDevice endpoint id ("{0.0.0.00000000}.{GUID}") from a persisted policy string.
    public static string? ParseEndpointId(string? persisted)
    {
        if (string.IsNullOrWhiteSpace(persisted))
        {
            return null;
        }

        var value = persisted.Trim();
        var pipe = value.IndexOf('|');
        if (pipe >= 0)
        {
            value = value[..pipe];
        }

        if (value.StartsWith("{", StringComparison.Ordinal))
        {
            var dot = value.IndexOf('.');
            if (dot > 0 && dot + 1 < value.Length)
            {
                value = value[(dot + 1)..];
            }
        }

        const string token = "MMDEVAPI#";
        var index = value.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            value = value[(index + token.Length)..];
        }

        var lastHash = value.LastIndexOf('#');
        if (lastHash > 0)
        {
            value = value[..lastHash];
        }

        return value.Length > 0 ? value : null;
    }

    public string? GetEndpoint(uint pid, AudioFlow flow)
    {
        return ParseEndpointId(GetPersistedRaw(pid, flow, ERole.Console));
    }

    internal string GetPersistedRaw(uint pid, AudioFlow flow, ERole role)
    {
        EnsureFactory();
        IntPtr handle = IntPtr.Zero;
        try
        {
            int hr;
            if (_win11 is not null)
            {
                hr = _win11.GetPersistedDefaultAudioEndpoint(pid, (EDataFlow)flow, role, out handle);
            }
            else if (_win10 is not null)
            {
                hr = _win10.GetPersistedDefaultAudioEndpoint(pid, (EDataFlow)flow, role, out handle);
            }
            else
            {
                return string.Empty;
            }

            return hr >= 0 ? HString.Read(handle) : string.Empty;
        }
        finally
        {
            HString.Delete(handle);
        }
    }

    // Pins the process to endpointId, or resets it to the system default when endpointId is null.
    // Returns true when at least one role was actually written (false when already pinned).
    public bool SetEndpoint(uint pid, AudioFlow flow, string? endpointId, RoleScope scope = RoleScope.All)
    {
        EnsureFactory();
        if (_win11 is null && _win10 is null)
        {
            throw new InvalidOperationException(InitError ?? "Per-app audio policy API is not available on this Windows build.");
        }

        var persisted = endpointId is null ? string.Empty : BuildPersistedId(endpointId, flow);
        var changed = false;

        foreach (var role in RolesFor(scope))
        {
            var current = GetPersistedRaw(pid, flow, role);
            if (string.Equals(current, persisted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var handle = HString.Create(persisted);
            try
            {
                int hr = _win11 is not null
                    ? _win11.SetPersistedDefaultAudioEndpoint(pid, (EDataFlow)flow, role, handle)
                    : _win10!.SetPersistedDefaultAudioEndpoint(pid, (EDataFlow)flow, role, handle);

                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }

                changed = true;
            }
            finally
            {
                HString.Delete(handle);
            }
        }

        return changed;
    }

    public void ResetEndpoint(uint pid, AudioFlow flow)
    {
        SetEndpoint(pid, flow, null);
    }

    public bool ClearAll()
    {
        EnsureFactory();
        int hr;
        if (_win11 is not null)
        {
            hr = _win11.ClearAllPersistedApplicationDefaultEndpoints();
        }
        else if (_win10 is not null)
        {
            hr = _win10.ClearAllPersistedApplicationDefaultEndpoints();
        }
        else
        {
            return false;
        }

        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return true;
    }

    private static IEnumerable<ERole> RolesFor(RoleScope scope) => scope switch
    {
        RoleScope.Console => new[] { ERole.Console },
        RoleScope.Multimedia => new[] { ERole.Multimedia },
        RoleScope.Communications => new[] { ERole.Communications },
        _ => AllRoles,
    };

    private void EnsureFactory()
    {
        if (_probed || _disposed)
        {
            return;
        }

        _probed = true;
        Exception? lastError = null;

        foreach (var className in CandidateClassNames)
        {
            if (_isWin11)
            {
                try
                {
                    var iid = IidWin11;
                    if (WinRtFactory.GetFactory(className, iid) is IAudioPolicyConfigFactoryWin11 win11)
                    {
                        _win11 = win11;
                        FactoryDescription = $"{className} (Win11 layout)";
                        return;
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            try
            {
                var iid = IidWin10;
                if (WinRtFactory.GetFactory(className, iid) is IAudioPolicyConfigFactoryWin10 win10)
                {
                    _win10 = win10;
                    FactoryDescription = $"{className} (Win10 layout)";
                    return;
                }
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        InitError = lastError is not null
            ? $"Failed to activate audio policy factory: {lastError.Message}"
            : "Audio policy factory is not available on this Windows build.";
        FactoryDescription = "unavailable";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        // The activation factory is a process-wide singleton; do not call FinalReleaseComObject
        // here because another AudioPolicyService instance in the same process may still use it.
        _win11 = null;
        _win10 = null;
    }
}
