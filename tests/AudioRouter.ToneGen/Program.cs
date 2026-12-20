using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioRouter.ToneGen;

// Small helper that plays a sine tone. Used by SelfTest and by manual routing checks (a
// controllable "app" that shows up as an audio session).
//   --api wasapi  : raw WASAPI shared mode on the default endpoint (or --device). Raw WASAPI apps
//                   do not implement stream routing, so an existing stream stays on its device.
//   --api waveout : winmm waveOut (WAVE_MAPPER). The WAVE API implements stream routing, like most
//                   real apps (browsers, games using DirectSound/XAudio2/MediaFoundation).
internal static class Program
{
    private static int Main(string[] args)
    {
        var seconds = 5.0;
        var frequency = 440.0;
        var gain = 0.05;
        var delayMs = 0;
        var startDelayMs = 0;
        var api = "wasapi";
        string? deviceArg = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (arg)
            {
                case "--seconds":
                    seconds = double.Parse(Next() ?? "5", System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--freq":
                    frequency = double.Parse(Next() ?? "440", System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--gain":
                    gain = double.Parse(Next() ?? "0.05", System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--delay-ms":
                    delayMs = int.Parse(Next() ?? "0", System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--start-delay-ms":
                    startDelayMs = int.Parse(Next() ?? "0", System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--device":
                    deviceArg = Next();
                    break;
                case "--api":
                    api = (Next() ?? "wasapi").ToLowerInvariant();
                    break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {arg}");
                    return 2;
            }
        }

        try
        {
            Console.WriteLine($"ToneGen pid={Environment.ProcessId} api={api}");
            Console.Out.Flush();

            if (delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }

            if (api == "waveout")
            {
                PlayWaveOut(seconds, frequency, gain, startDelayMs);
            }
            else
            {
                PlayWasapi(seconds, frequency, gain, startDelayMs, deviceArg);
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ToneGen failed: {ex.Message}");
            return 1;
        }
    }

    private static void PlayWasapi(double seconds, double frequency, double gain, int startDelayMs, string? deviceArg)
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice device = string.IsNullOrEmpty(deviceArg)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : FindDevice(enumerator, deviceArg) ?? throw new InvalidOperationException($"Render device not found: {deviceArg}");

        using (device)
        {
            Console.WriteLine($"device='{device.FriendlyName}' id={device.ID}");
            Console.Out.Flush();

            var mix = device.AudioClient.MixFormat;
            var format = WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);
            var sine = new SineProvider(format, frequency, gain);

            using var output = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
            output.Init(new SampleToWaveProvider(sine));
            Console.WriteLine("initialized");
            Console.Out.Flush();
            if (startDelayMs > 0)
            {
                Thread.Sleep(startDelayMs);
            }

            output.Play();
            Console.WriteLine("playing");
            Console.Out.Flush();
            Thread.Sleep((int)(seconds * 1000));
            output.Stop();
        }
    }

    private static void PlayWaveOut(double seconds, double frequency, double gain, int startDelayMs)
    {
        var format = new WaveFormat(44100, 16, 2);
        var sine = new SineProvider(WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels), frequency, gain);

        using var output = new WaveOutEvent { DesiredLatency = 150 };
        output.Init(new SampleToWaveProvider16(sine));
        Console.WriteLine("initialized");
        Console.Out.Flush();
        if (startDelayMs > 0)
        {
            Thread.Sleep(startDelayMs);
        }

        output.Play();
        Console.WriteLine("playing");
        Console.Out.Flush();
        Thread.Sleep((int)(seconds * 1000));
        output.Stop();
    }

    private static MMDevice? FindDevice(MMDeviceEnumerator enumerator, string query)
    {
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (string.Equals(device.ID, query, StringComparison.OrdinalIgnoreCase) ||
                device.FriendlyName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return device;
            }

            device.Dispose();
        }

        return null;
    }

    private sealed class SineProvider : ISampleProvider
    {
        private readonly double _frequency;
        private readonly double _gain;
        private double _phase;

        public SineProvider(WaveFormat format, double frequency, double gain)
        {
            WaveFormat = format;
            _frequency = frequency;
            _gain = gain;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            var step = 2 * Math.PI * _frequency / WaveFormat.SampleRate;
            for (var i = 0; i < count; i++)
            {
                buffer[offset + i] = (float)(Math.Sin(_phase) * _gain);
                _phase += step;
                if (_phase > Math.PI * 2)
                {
                    _phase -= Math.PI * 2;
                }
            }

            return count;
        }
    }
}
