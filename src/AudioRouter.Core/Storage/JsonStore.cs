using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioRouter.Core.Storage;

public static class JsonStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Load<T>(string path, Func<T> createDefault) where T : class
    {
        if (!File.Exists(path))
        {
            return createDefault();
        }

        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return createDefault();
            }

            return JsonSerializer.Deserialize<T>(json, Options) ?? createDefault();
        }
        catch (Exception)
        {
            BackupCorrupt(path);
            return createDefault();
        }
    }

    public static void Save<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(value, Options);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);

        Exception? lastError = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(temp, path);
                }

                return;
            }
            catch (IOException ex)
            {
                lastError = ex;
                Thread.Sleep(40 * (attempt + 1));
            }
            catch (UnauthorizedAccessException ex)
            {
                lastError = ex;
                Thread.Sleep(40 * (attempt + 1));
            }
        }

        try
        {
            File.Copy(temp, path, overwrite: true);
            File.Delete(temp);
        }
        catch
        {
            throw lastError ?? new IOException($"Could not save {path}");
        }
    }

    private static void BackupCorrupt(string path)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(path, $"{path}.corrupt-{stamp}.json", overwrite: true);
        }
        catch
        {
            // best effort
        }
    }
}
